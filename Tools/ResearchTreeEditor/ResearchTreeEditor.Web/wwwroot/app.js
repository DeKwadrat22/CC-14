const GRID = 150;
const NODE_WIDTH = 90;
const NODE_HEIGHT = 90;
const GAME_ORIGIN_X = 45;
const GAME_ORIGIN_Y = 250;
const MIN_ZOOM = 0.2;
const MAX_ZOOM = 2;

let state = null;
let byId = new Map();
let selectedId = null;
let activeCategory = null;
let zoom = 1;
let panX = GAME_ORIGIN_X;
let panY = GAME_ORIGIN_Y;
let dragging = null;
let panning = null;
let linking = null;
let dirty = false;
let saving = false;
let undoStack = [];
let redoStack = [];

const viewport = document.getElementById("viewport");
const world = document.getElementById("world");
const nodes = document.getElementById("nodes");
const edgeLayer = document.getElementById("edge-layer");
const tempEdge = document.getElementById("temp-edge");
const categories = document.getElementById("categories");
const library = document.getElementById("library");
const librarySearch = document.getElementById("library-search");
const search = document.getElementById("search");
const inspector = document.getElementById("inspector");
const status = document.getElementById("status");
const issuesBox = document.getElementById("issues");
const saveButton = document.getElementById("save");

fetch("/api/state")
  .then(response => response.json())
  .then(data => {
    state = data;
    byId = new Map(state.technologies.map(x => [x.id, x]));
    activeCategory = state.categories[0]?.id ?? null;
    renderAll();
    setStatus(`${state.technologies.length} technologies loaded`);
  })
  .catch(error => setStatus(`Load failed: ${error.message}`, true));

saveButton.addEventListener("click", save);
document.getElementById("clear-board").addEventListener("click", clearBoard);
document.getElementById("zoom-in").addEventListener("click", () => setZoom(zoom * 1.2));
document.getElementById("zoom-out").addEventListener("click", () => setZoom(zoom / 1.2));
document.getElementById("zoom-fit").addEventListener("click", fitBoard);
document.getElementById("zoom-reset").addEventListener("click", resetGameView);
search.addEventListener("input", renderLibrary);
librarySearch.addEventListener("input", renderLibrary);

viewport.addEventListener("pointerdown", event => {
  if (event.target !== viewport && event.target !== world && event.target !== nodes && event.target.tagName.toLowerCase() !== "svg") {
    return;
  }

  panning = {
    x: event.clientX,
    y: event.clientY,
    panX,
    panY
  };
  viewport.classList.add("panning");
  viewport.setPointerCapture(event.pointerId);
});

viewport.addEventListener("pointermove", event => {
  if (panning) {
    panX = panning.panX + event.clientX - panning.x;
    panY = panning.panY + event.clientY - panning.y;
    applyTransform();
  }

  if (linking) {
    const point = getWorldPoint(event.clientX, event.clientY);
    linking.point = point;
    updateTempEdge();
  }
});

viewport.addEventListener("pointerup", () => {
  if (panning) {
    panning = null;
    viewport.classList.remove("panning");
  }

  if (linking) {
    const element = document.elementFromPoint(linking.clientX, linking.clientY);
    const targetNode = element?.closest("[data-node-id]");
    const targetId = targetNode?.dataset.nodeId;
    if (targetId && targetId !== linking.sourceId) {
      const target = byId.get(targetId);
      if (target && !target.prerequisites.includes(linking.sourceId)) {
        pushUndo();
        target.prerequisites.push(linking.sourceId);
        markDirty();
        renderAll();
      }
    }

    linking = null;
    tempEdge.setAttribute("d", "");
  }
});

viewport.addEventListener("pointercancel", () => {
  panning = null;
  linking = null;
  tempEdge.setAttribute("d", "");
});

viewport.addEventListener("wheel", event => {
  event.preventDefault();
  const point = getWorldPoint(event.clientX, event.clientY);
  const next = Math.min(MAX_ZOOM, Math.max(MIN_ZOOM, zoom * (event.deltaY > 0 ? 0.9 : 1.1)));
  panX = point.screenX - point.x * next;
  panY = point.screenY - point.y * next;
  zoom = next;
  applyTransform();
}, { passive: false });

viewport.addEventListener("dragover", event => event.preventDefault());
viewport.addEventListener("drop", event => {
  event.preventDefault();
  const id = event.dataTransfer.getData("text/plain");
  const tech = byId.get(id);
  if (!tech || !state)
    return;

  const point = getWorldPoint(event.clientX, event.clientY);
  pushUndo();
  tech.x = Math.max(0, Math.floor(point.x / GRID));
  tech.y = Math.max(0, Math.floor(point.y / GRID));
  tech.placed = true;
  tech.usedInTree = true;
  selectedId = id;
  markDirty();
  renderAll();
});

window.addEventListener("pointermove", event => {
  if (!dragging || !state)
    return;

  const tech = byId.get(dragging.id);
  if (!tech)
    return;

  const dx = (event.clientX - dragging.clientX) / zoom / GRID;
  const dy = (event.clientY - dragging.clientY) / zoom / GRID;
  tech.x = Math.max(0, Math.round(dragging.startX + dx));
  tech.y = Math.max(0, Math.round(dragging.startY + dy));

  const element = nodes.querySelector(`[data-node-id="${CSS.escape(tech.id)}"]`);
  if (element)
    setNodePosition(element, tech);

  renderEdges();
});

window.addEventListener("pointerup", () => {
  if (dragging) {
    dragging = null;
    renderInspector();
  }
});

window.addEventListener("keydown", event => {
  if (!(event.ctrlKey || event.metaKey))
    return;

  if (event.key.toLowerCase() === "z" && !event.shiftKey) {
    event.preventDefault();
    undo();
  } else if (event.key.toLowerCase() === "y" || (event.key.toLowerCase() === "z" && event.shiftKey)) {
    event.preventDefault();
    redo();
  }
});

function renderAll() {
  renderCategories();
  renderLibrary();
  renderNodes();
  renderEdges();
  renderInspector();
  renderIssues(state?.issues ?? []);
  applyTransform();
}

function setStatus(message, error = false) {
  status.textContent = message;
  status.classList.toggle("dirty", error || dirty);
}

function markDirty() {
  dirty = true;
  setStatus("Unsaved changes", true);
}

function snapshot() {
  return JSON.parse(JSON.stringify(state.technologies));
}

function pushUndo() {
  if (!state)
    return;

  undoStack.push(snapshot());
  if (undoStack.length > 100)
    undoStack.shift();
  redoStack = [];
}

function restore(techs) {
  state.technologies = techs;
  byId = new Map(techs.map(x => [x.id, x]));
  markDirty();
  renderAll();
}

function undo() {
  if (undoStack.length === 0)
    return;

  redoStack.push(snapshot());
  restore(undoStack.pop());
}

function redo() {
  if (redoStack.length === 0)
    return;

  undoStack.push(snapshot());
  restore(redoStack.pop());
}

function applyTransform() {
  world.style.transform = `translate(${panX}px, ${panY}px) scale(${zoom})`;
}

function setZoom(next) {
  const center = getViewportCenterWorld();
  zoom = Math.min(MAX_ZOOM, Math.max(MIN_ZOOM, next));
  panX = center.screenX - center.x * zoom;
  panY = center.screenY - center.y * zoom;
  applyTransform();
}

function getViewportCenterWorld() {
  const rect = viewport.getBoundingClientRect();
  const screenX = rect.width / 2;
  const screenY = rect.height / 2;
  return {
    screenX,
    screenY,
    x: (screenX - panX) / zoom,
    y: (screenY - panY) / zoom
  };
}

function getWorldPoint(clientX, clientY) {
  const rect = viewport.getBoundingClientRect();
  const screenX = clientX - rect.left;
  const screenY = clientY - rect.top;
  return {
    screenX,
    screenY,
    x: (screenX - panX) / zoom,
    y: (screenY - panY) / zoom
  };
}

function escapeHtml(value) {
  return String(value ?? "")
    .replaceAll("&", "&amp;")
    .replaceAll("<", "&lt;")
    .replaceAll(">", "&gt;")
    .replaceAll('"', "&quot;")
    .replaceAll("'", "&#039;");
}

function disciplineColor(tech) {
  return state.disciplines.find(x => x.id === tech.discipline)?.color ?? "#5b7899";
}

function textureUrl(tech) {
  if (!tech.iconSprite || !tech.iconState)
    return "";

  return `/textures/${encodeURI(tech.iconSprite)}/${encodeURI(tech.iconState)}.png`;
}

function setNodePosition(element, tech) {
  element.style.left = `${tech.x * GRID}px`;
  element.style.top = `${tech.y * GRID}px`;
}

function renderNodes() {
  const placed = state.technologies.filter(x => x.placed);
  nodes.innerHTML = placed.map(tech => {
    const icon = textureUrl(tech);
    const iconHtml = icon ? `<img class="node-icon" src="${escapeHtml(icon)}" onerror="this.style.display='none'">` : "";
    const used = tech.usedInTree ?? tech.placed;
    return `
      <div class="node ${tech.id === selectedId ? "selected" : ""} ${tech.hidden ? "hidden-tech" : ""} ${used ? "" : "unused"}"
           data-node-id="${escapeHtml(tech.id)}"
           style="left:${tech.x * GRID}px;top:${tech.y * GRID}px"
           title="${escapeHtml(tech.displayName || tech.name)} (${escapeHtml(tech.id)})${used ? "" : " [unused]"}">
        <div class="port in" data-in="${escapeHtml(tech.id)}"></div>
        <div class="node-card">${iconHtml}</div>
        <div class="port out" data-out="${escapeHtml(tech.id)}" title="Drag to another node to add prerequisite"></div>
      </div>`;
  }).join("");

  for (const element of nodes.querySelectorAll(".node")) {
    element.addEventListener("pointerdown", event => {
      if (event.target.closest(".port"))
        return;

      event.stopPropagation();
      selectedId = element.dataset.nodeId;
      const tech = byId.get(selectedId);
      if (!tech)
        return;

      pushUndo();
      dragging = {
        id: selectedId,
        clientX: event.clientX,
        clientY: event.clientY,
        startX: tech.x,
        startY: tech.y
      };
      element.setPointerCapture(event.pointerId);
      renderNodeSelection();
      renderInspector();
    });

    const out = element.querySelector(".port.out");
    out.addEventListener("pointerdown", event => {
      event.stopPropagation();
      const point = getWorldPoint(event.clientX, event.clientY);
      linking = {
        sourceId: element.dataset.nodeId,
        clientX: event.clientX,
        clientY: event.clientY,
        point
      };
      updateTempEdge();
    });
  }
}

function renderNodeSelection() {
  for (const element of nodes.querySelectorAll(".node"))
    element.classList.toggle("selected", element.dataset.nodeId === selectedId);
}

function center(tech) {
  return {
    x: tech.x * GRID + NODE_WIDTH / 2,
    y: tech.y * GRID + NODE_HEIGHT / 2
  };
}

function normalizedColor(value) {
  const color = (value ?? "").trim();
  const lower = color.toLowerCase();
  if (!color || lower === "white" || lower === "#fff" || lower === "#ffffff")
    return "#ffffff";

  return color;
}

function edgeColor(source, target) {
  const sourceColor = normalizedColor(source.lineColor);
  if (sourceColor !== "#ffffff")
    return sourceColor;

  return normalizedColor(target.lineColor);
}

function edgePath(from, to, side) {
  const a = center(from);
  const b = center(to);
  if (side === "Top" || side === "Bottom")
    return `M ${a.x} ${a.y} L ${a.x} ${b.y} L ${b.x} ${b.y}`;

  return `M ${a.x} ${a.y} L ${b.x} ${a.y} L ${b.x} ${b.y}`;
}

function renderEdges() {
  if (!state)
    return;

  const paths = [];
  for (const tech of state.technologies) {
    if (!tech.placed)
      continue;

    for (const prerequisite of tech.prerequisites) {
      const source = byId.get(prerequisite);
      if (!source || !source.placed)
        continue;

      const targetSide = tech.lineConnectSides?.[prerequisite] ?? "Center";
      const color = edgeColor(source, tech);
      paths.push(`<path class="edge" style="stroke:${escapeHtml(color)}" d="${edgePath(source, tech, targetSide)}"></path>`);
    }
  }

  edgeLayer.innerHTML = paths.join("");
  updateTempEdge();
}

function updateTempEdge() {
  if (!linking) {
    tempEdge.setAttribute("d", "");
    return;
  }

  const source = byId.get(linking.sourceId);
  if (!source || !source.placed) {
    tempEdge.setAttribute("d", "");
    return;
  }

  const a = center(source);
  const b = linking.point;
  tempEdge.setAttribute("d", `M ${a.x} ${a.y} L ${b.x} ${a.y} L ${b.x} ${b.y}`);
}

function renderCategories() {
  categories.innerHTML = state.categories.map(category =>
    `<button class="category ${category.id === activeCategory ? "active" : ""}" data-category="${escapeHtml(category.id)}">${escapeHtml(category.name)}</button>`
  ).join("");

  for (const button of categories.querySelectorAll(".category")) {
    button.addEventListener("click", () => {
      activeCategory = button.dataset.category;
      renderCategories();
      renderLibrary();
    });
  }
}

function renderLibrary() {
  if (!state)
    return;

  const text = `${search.value} ${librarySearch.value}`.trim().toLowerCase();
  const items = state.technologies.filter(tech => {
    if (activeCategory && tech.category !== activeCategory)
      return false;

    if (!text)
      return true;

    return `${tech.displayName} ${tech.name} ${tech.id}`.toLowerCase().includes(text);
  });

  library.innerHTML = items.map(tech => {
    const used = tech.usedInTree ?? tech.placed;
    return `
    <div class="chip ${used ? "placed" : "unused"}" draggable="true" data-chip-id="${escapeHtml(tech.id)}" title="${used ? "Drag to move this technology" : "Unused - not in graphical tree"}">
      <div class="chip-title">${escapeHtml(tech.displayName || tech.name)}</div>
      <div class="chip-meta">${escapeHtml(tech.id)} · T${tech.tier} · ${escapeHtml(tech.category)}${used ? "" : " · unused"}</div>
    </div>
  `;
  }).join("");

  for (const chip of library.querySelectorAll(".chip")) {
    chip.addEventListener("dragstart", event => {
      event.dataTransfer.setData("text/plain", chip.dataset.chipId);
      event.dataTransfer.effectAllowed = "copy";
    });

    chip.addEventListener("click", () => {
      selectedId = chip.dataset.chipId;
      renderNodeSelection();
      renderInspector();
    });
  }
}

function renderInspector() {
  const tech = selectedId ? byId.get(selectedId) : null;
  if (!tech) {
    inspector.classList.add("hidden");
    inspector.innerHTML = "";
    return;
  }

  inspector.classList.remove("hidden");
  const allTechs = state.technologies
    .filter(x => x.id !== tech.id)
    .sort((a, b) => a.displayName.localeCompare(b.displayName));
  const currentSide = tech.prerequisites.length > 0
    ? (tech.lineConnectSides?.[tech.prerequisites[0]] ?? "Center")
    : "Center";

  inspector.innerHTML = `
    <h2>${escapeHtml(tech.displayName || tech.name)}</h2>
    <div>${escapeHtml(tech.id)}</div>
    <div>File: ${escapeHtml(tech.category)}</div>
    <div>Discipline: ${escapeHtml(tech.discipline)}</div>
        <div>Hidden: ${tech.hidden ? "yes" : "no"}</div>
    <div>Position: ${tech.x}, ${tech.y}</div>
    <div class="inspector-row">
      <label>Tier <input id="tech-tier" type="number" min="1" step="1" value="${tech.tier}"></label>
      <label>Cost <input id="tech-cost" type="number" min="0" step="1" value="${tech.cost}"></label>
      <button id="apply-tier-cost">Apply</button>
    </div>
    <div class="inspector-row">
      <button id="remove-from-board">Reset position to 0,0</button>
    </div>
    <h3>Prerequisites</h3>
    <div class="inspector-list">
      ${tech.prerequisites.map(id => `<span class="tag">${escapeHtml(id)}<button data-remove-prereq="${escapeHtml(id)}">×</button></span>`).join("") || "<span>None</span>"}
    </div>
    <div class="inspector-row">
      <select id="add-prereq">
        ${allTechs.map(x => `<option value="${escapeHtml(x.id)}">${escapeHtml(x.displayName || x.name)}</option>`).join("")}
      </select>
      <button id="add-prereq-button">Add</button>
    </div>
    <h3>Line</h3>
    <div class="inspector-row">
      <input id="line-color" type="text" value="${escapeHtml(tech.lineColor || "White")}" placeholder="Line color">
      <button id="apply-line-color">Apply</button>
    </div>
    <div class="inspector-list">
      ${Object.entries(tech.lineConnectSides ?? {}).map(([id, side]) => `<span class="tag">${escapeHtml(id)}: ${escapeHtml(side)}<button data-remove-side="${escapeHtml(id)}">×</button></span>`).join("") || "<span>Default sides</span>"}
    </div>
    <div class="inspector-row">
      <select id="side-prereq">
        ${tech.prerequisites.map(id => `<option value="${escapeHtml(id)}">${escapeHtml(id)}</option>`).join("")}
      </select>
      <select id="side-value">
        <option ${currentSide === "Center" ? "selected" : ""}>Center</option>
        <option ${currentSide === "Left" ? "selected" : ""}>Left</option>
        <option ${currentSide === "Right" ? "selected" : ""}>Right</option>
        <option ${currentSide === "Top" ? "selected" : ""}>Top</option>
        <option ${currentSide === "Bottom" ? "selected" : ""}>Bottom</option>
      </select>
      <button id="add-side">Set</button>
    </div>
  `;

  const applyTierCost = () => {
    const tier = Number.parseInt(document.getElementById("tech-tier").value, 10);
    const cost = Number.parseInt(document.getElementById("tech-cost").value, 10);
    if (!Number.isFinite(tier) || !Number.isFinite(cost))
      return;

    pushUndo();
    tech.tier = Math.max(1, tier);
    tech.cost = Math.max(0, cost);
    markDirty();
    renderAll();
  };

  document.getElementById("apply-tier-cost").addEventListener("click", applyTierCost);
  document.getElementById("tech-tier").addEventListener("change", applyTierCost);
  document.getElementById("tech-cost").addEventListener("change", applyTierCost);

  document.getElementById("remove-from-board").addEventListener("click", () => {
    pushUndo();
    tech.placed = true;
    tech.x = 0;
    tech.y = 0;
    markDirty();
    renderAll();
  });

  document.getElementById("add-prereq-button").addEventListener("click", () => {
    const select = document.getElementById("add-prereq");
    if (!select.value || tech.prerequisites.includes(select.value))
      return;

    pushUndo();
    tech.prerequisites.push(select.value);
    markDirty();
    renderAll();
  });

  for (const button of inspector.querySelectorAll("[data-remove-prereq]")) {
    button.addEventListener("click", () => {
      pushUndo();
      tech.prerequisites = tech.prerequisites.filter(x => x !== button.dataset.removePrereq);
      if (tech.lineConnectSides)
        delete tech.lineConnectSides[button.dataset.removePrereq];
      markDirty();
      renderAll();
    });
  }

  document.getElementById("apply-line-color").addEventListener("click", () => {
    pushUndo();
    tech.lineColor = document.getElementById("line-color").value.trim();
    markDirty();
    renderAll();
  });

  document.getElementById("add-side").addEventListener("click", () => {
    const select = document.getElementById("side-prereq");
    if (!select.value)
      return;

    pushUndo();
    const side = document.getElementById("side-value").value;
    if (side === "Center") {
      delete tech.lineConnectSides?.[select.value];
    } else {
      tech.lineConnectSides ??= {};
      tech.lineConnectSides[select.value] = side;
    }

    markDirty();
    renderAll();
  });

  for (const button of inspector.querySelectorAll("[data-remove-side]")) {
    button.addEventListener("click", () => {
      pushUndo();
      delete tech.lineConnectSides?.[button.dataset.removeSide];
      markDirty();
      renderAll();
    });
  }
}

function renderIssues(issues) {
  const errors = issues.filter(x => x.severity === "error").length;
  const warnings = issues.filter(x => x.severity === "warning").length;
  if (issues.length === 0) {
    issuesBox.classList.add("hidden");
    issuesBox.innerHTML = "";
    return;
  }

  issuesBox.classList.remove("hidden");
  issuesBox.innerHTML = `<div><strong>${errors} error(s), ${warnings} warning(s)</strong></div>` +
    issues.map(issue => `
      <div class="issue ${escapeHtml(issue.severity)}">
        <div>${escapeHtml(issue.message)}</div>
        <div>${escapeHtml(issue.techId)} ${escapeHtml(issue.sourceFile)}</div>
      </div>
    `).join("");
}

function clearBoard() {
  if (!state)
    return;

  pushUndo();
  for (const tech of state.technologies) {
    tech.placed = true;
    tech.x = 0;
    tech.y = 0;
  }

  selectedId = null;
  markDirty();
  renderAll();
}

function fitBoard() {
  if (!state)
    return;

  const placed = state.technologies.filter(x => x.placed);
  if (placed.length === 0) {
    resetGameView();
    return;
  }

  const minX = Math.min(...placed.map(x => x.x)) * GRID;
  const minY = Math.min(...placed.map(x => x.y)) * GRID;
  const maxX = Math.max(...placed.map(x => x.x)) * GRID + NODE_WIDTH;
  const maxY = Math.max(...placed.map(x => x.y)) * GRID + NODE_HEIGHT;
  const rect = viewport.getBoundingClientRect();
  zoom = Math.min(1.4, Math.max(MIN_ZOOM, Math.min((rect.width - 80) / (maxX - minX), (rect.height - 80) / (maxY - minY))));
  panX = (rect.width - (maxX - minX) * zoom) / 2 - minX * zoom;
  panY = (rect.height - (maxY - minY) * zoom) / 2 - minY * zoom;
  applyTransform();
}

function resetGameView() {
  zoom = 1;
  panX = GAME_ORIGIN_X;
  panY = GAME_ORIGIN_Y;
  applyTransform();
}

function save() {
  if (!state || saving)
    return;

  saving = true;
  saveButton.disabled = true;
  setStatus("Saving...");
  fetch("/api/save", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ technologies: state.technologies })
  })
    .then(response => response.json())
    .then(result => {
      state.issues = result.issues ?? [];
      renderIssues(state.issues);
      if (result.saved) {
        dirty = false;
        setStatus(`Saved ${result.changedFiles?.length ?? 0} file(s)`);
      } else {
        const error = state.issues.find(x => x.severity === "error");
        setStatus(error?.message ?? "Save blocked by errors", true);
      }
    })
    .catch(error => setStatus(`Save failed: ${error.message}`, true))
    .finally(() => {
      saving = false;
      saveButton.disabled = false;
    });
}
