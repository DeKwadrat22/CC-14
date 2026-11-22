@echo off
setlocal
set "SCRIPT_DIR=%~dp0"
set "EDITOR_PROJECT=%SCRIPT_DIR%ResearchTreeEditor.Web\ResearchTreeEditor.Web.csproj"

tasklist /FI "IMAGENAME eq ResearchTreeEditor.Web.exe" | findstr /I "ResearchTreeEditor.Web.exe" >nul
if not errorlevel 1 (
  echo.
  echo The research tree editor is already running.
  echo Close its console window before starting it again.
  pause
  exit /b 1
)

echo Building Research Tree Editor...
dotnet build "%EDITOR_PROJECT%" -c Release --nologo
if errorlevel 1 (
  echo.
  echo Editor build failed.
  pause
  exit /b 1
)

title Research Tree Editor
echo Starting Research Tree Editor...
echo Open http://localhost:5199 when the server is ready.
cd /d "%SCRIPT_DIR%..\.."
dotnet run --project "%EDITOR_PROJECT%" -c Release --no-build -- --urls http://localhost:5199
if errorlevel 1 (
  echo.
  echo Editor failed to start.
  pause
)
endlocal
