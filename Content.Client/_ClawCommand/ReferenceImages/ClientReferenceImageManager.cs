// SPDX-License-Identifier: AGPL-3.0-or-later

using System.IO;
using System.Threading.Tasks;
using Content.Shared._ClawCommand.CCVar;
using Content.Shared._ClawCommand.ReferenceImages;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.Network;
using Robust.Shared.Timing;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace Content.Client._ClawCommand.ReferenceImages;

/// <summary>
/// Claw Command - client side of character reference images: talking to the server, shrinking images
/// before upload, and a reference-counted texture cache so windows can share images.
/// </summary>
public sealed partial class ClientReferenceImageManager
{
    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ILogManager _logManager = default!;
    [Dependency] private IClientNetManager _net = default!;

    private ISawmill _sawmill = default!;

    /// <summary>
    /// Textures nobody is looking at are kept around for a bit in case they are needed again.
    /// </summary>
    private const int MaxIdleTextures = 16;

    private static readonly TimeSpan FailedRetryDelay = TimeSpan.FromSeconds(5);

    private readonly Dictionary<string, CacheEntry> _textures = new();
    private readonly LinkedList<string> _idle = new();
    private readonly Dictionary<string, List<Action<Texture?>>> _pending = new();
    private readonly Dictionary<string, TimeSpan> _failed = new();

    /// <summary>
    /// Claw Command - hashes whose data arrived and is being decoded. They stay in <see cref="_pending"/> until the
    /// texture is ready, so asking again meanwhile waits for it instead of downloading it a second time.
    /// </summary>
    private readonly HashSet<string> _decoding = new();

    /// <summary>
    /// Claw Command - bumped by <see cref="ClearAll"/>, so a decode that finishes after a disconnect is thrown away.
    /// </summary>
    private int _generation;

    /// <summary>
    /// Raised when the server sends the image slots of one of our characters (also after uploads/deletes).
    /// </summary>
    public event Action<MsgReferenceImageSlotState>? SlotStateReceived;

    public void Initialize()
    {
        _sawmill = _logManager.GetSawmill("refimages");

        _net.RegisterNetMessage<MsgReferenceImageUpload>();
        _net.RegisterNetMessage<MsgReferenceImageDelete>();
        _net.RegisterNetMessage<MsgReferenceImageSlotRequest>();
        _net.RegisterNetMessage<MsgReferenceImageSlotState>(msg => SlotStateReceived?.Invoke(msg));
        _net.RegisterNetMessage<MsgReferenceImageRequest>();
        _net.RegisterNetMessage<MsgReferenceImageData>(OnImageData);

        _net.Disconnect += (_, _) => ClearAll();
    }

    #region Own character slots

    public void RequestSlot(int characterSlot)
    {
        if (_net.IsConnected)
            _net.ClientSendMessage(new MsgReferenceImageSlotRequest { CharacterSlot = characterSlot });
    }

    public void Upload(int characterSlot, int imageIndex, byte[] data)
    {
        _net.ClientSendMessage(new MsgReferenceImageUpload
        {
            CharacterSlot = characterSlot,
            ImageIndex = (byte) imageIndex,
            Data = data,
        });
    }

    public void Delete(int characterSlot, int imageIndex)
    {
        _net.ClientSendMessage(new MsgReferenceImageDelete
        {
            CharacterSlot = characterSlot,
            ImageIndex = (byte) imageIndex,
        });
    }

    /// <summary>
    /// Decodes a picked file and shrinks it to the server's storage size, so the upload is small.
    /// The server still sanitizes and re-encodes whatever arrives.
    /// </summary>
    public Task<(byte[]? Data, ReferenceImageError Error)> PrepareUploadAsync(Stream file)
    {
        var maxFileBytes = Math.Max(1, _cfg.GetCVar(ClawCCVars.ReferenceImageMaxFileMb)) * 1024L * 1024L;
        var maxUploadBytes = Math.Max(1, _cfg.GetCVar(ClawCCVars.ReferenceImageMaxUploadKb)) * 1024L;
        var maxDimension = Math.Max(64, _cfg.GetCVar(ClawCCVars.ReferenceImageMaxDimension));

        // Read the file on this thread (the stream belongs to the file dialog), bounded by the limit.
        var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = file.Read(chunk, 0, chunk.Length)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > maxFileBytes)
                return Task.FromResult<(byte[]?, ReferenceImageError)>((null, ReferenceImageError.TooLarge));
        }

        buffer.Position = 0;
        return Task.Run(() => Shrink(buffer, maxDimension, maxUploadBytes));
    }

    private static (byte[]? Data, ReferenceImageError Error) Shrink(MemoryStream source, int maxDimension, long maxUploadBytes)
    {
        try
        {
            using var image = Image.Load<Rgba32>(source);
            if (image.Width < 16 || image.Height < 16)
                return (null, ReferenceImageError.BadDimensions);

            var scale = Math.Min(1f, maxDimension / (float) Math.Max(image.Width, image.Height));
            var width = Math.Max(1, (int) MathF.Round(image.Width * scale));
            var height = Math.Max(1, (int) MathF.Round(image.Height * scale));

            using var resized = scale < 1f
                ? image.Clone(x => x.Resize(width, height))
                : image.Clone();

            using var output = new MemoryStream();
            resized.SaveAsPng(output);
            if (output.Length <= maxUploadBytes)
                return (output.ToArray(), ReferenceImageError.None);

            // Too big as PNG (a photo, most likely): JPEG it instead.
            output.SetLength(0);
            resized.SaveAsJpeg(output);
            return output.Length <= maxUploadBytes
                ? (output.ToArray(), ReferenceImageError.None)
                : (null, ReferenceImageError.TooLarge);
        }
        catch (Exception)
        {
            return (null, ReferenceImageError.UnsupportedFormat);
        }
    }

    #endregion

    #region Texture cache

    /// <summary>
    /// Gets the texture for an image hash, fetching it from the server if needed. Every successful call
    /// (callback with a texture) must be balanced by <see cref="Release"/> once the caller stops showing it.
    /// </summary>
    public void Acquire(string hash, Action<Texture?> callback)
    {
        if (!CharacterReferenceImages.IsValidHash(hash))
        {
            callback(null);
            return;
        }

        if (_textures.TryGetValue(hash, out var entry))
        {
            if (entry.RefCount++ == 0 && entry.IdleNode != null)
            {
                _idle.Remove(entry.IdleNode);
                entry.IdleNode = null;
            }

            callback(entry.Texture);
            return;
        }

        if (_failed.TryGetValue(hash, out var retryAt) && _timing.RealTime < retryAt)
        {
            callback(null);
            return;
        }

        if (_pending.TryGetValue(hash, out var waiting))
        {
            waiting.Add(callback);
            return;
        }

        if (!_net.IsConnected)
        {
            callback(null);
            return;
        }

        _pending[hash] = new List<Action<Texture?>> { callback };
        _net.ClientSendMessage(new MsgReferenceImageRequest { Hash = hash });
    }

    public void Release(string hash)
    {
        if (!_textures.TryGetValue(hash, out var entry) || entry.RefCount <= 0)
            return;

        if (--entry.RefCount > 0)
            return;

        entry.IdleNode = _idle.AddLast(hash);
        while (_idle.Count > MaxIdleTextures && _idle.First is { } oldest)
        {
            _idle.RemoveFirst();
            if (_textures.Remove(oldest.Value, out var evicted))
                evicted.Texture.Dispose();
        }
    }

    private async void OnImageData(MsgReferenceImageData msg)
    {
        // Only accept images we actually asked for, once.
        if (!_pending.ContainsKey(msg.Hash) || !_decoding.Add(msg.Hash))
            return;

        var generation = _generation;
        OwnedTexture? texture = null;
        if (msg.Data.Length > 0)
        {
            try
            {
                var data = msg.Data;
                var image = await Task.Run(() => Image.Load<Rgba32>(new MemoryStream(data, writable: false)));
                using (image)
                {
                    texture = _clyde.LoadTextureFromImage(image, $"refimage-{msg.Hash[..8]}");
                }
            }
            catch (Exception e)
            {
                _sawmill.Warning($"Could not decode reference image {msg.Hash}: {e.Message}");
            }
        }

        // Disconnected (and cleared) while decoding: nobody is waiting any more.
        if (generation != _generation)
        {
            texture?.Dispose();
            return;
        }

        _decoding.Remove(msg.Hash);
        if (!_pending.Remove(msg.Hash, out var callbacks))
        {
            texture?.Dispose();
            return;
        }

        // Already cached somehow: keep the existing texture and hand that out.
        if (texture != null && _textures.TryGetValue(msg.Hash, out var existing))
        {
            texture.Dispose();
            texture = existing.Texture;
            if (existing.RefCount == 0 && existing.IdleNode != null)
            {
                _idle.Remove(existing.IdleNode);
                existing.IdleNode = null;
            }

            existing.RefCount += callbacks.Count;
            foreach (var callback in callbacks)
                callback(texture);

            return;
        }

        if (texture == null)
        {
            _failed[msg.Hash] = _timing.RealTime + FailedRetryDelay;
            foreach (var callback in callbacks)
            {
                callback(null);
            }

            return;
        }

        _failed.Remove(msg.Hash);
        _textures[msg.Hash] = new CacheEntry(texture) { RefCount = callbacks.Count };
        foreach (var callback in callbacks)
        {
            callback(texture);
        }
    }

    private void ClearAll()
    {
        foreach (var entry in _textures.Values)
        {
            entry.Texture.Dispose();
        }

        _textures.Clear();
        _idle.Clear();
        _failed.Clear();

        foreach (var callbacks in _pending.Values)
        {
            foreach (var callback in callbacks)
            {
                callback(null);
            }
        }

        _pending.Clear();
        _decoding.Clear();
        _generation++;
    }

    private sealed class CacheEntry(OwnedTexture texture)
    {
        public readonly OwnedTexture Texture = texture;
        public int RefCount;
        public LinkedListNode<string>? IdleNode;
    }

    #endregion
}
