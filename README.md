# Nova Optimizer

A native Windows optimization panel (no server, no browser): live system stats plus 81 tweaks
across Windows, Process Lowering, Network, Debloat, GPU and Extra pages.

## Install
Run **dist\NovaOptimizerSetup.msi**:
1. Welcome → **Next**
2. Choose a folder (type a path or click **Change...**). Leave **Create a desktop shortcut** ticked.
3. **Install**, then approve the Windows admin prompt.

You get a desktop shortcut and a Start menu entry. To uninstall, use Settings → Apps, or run the MSI again
and click **Remove**. Running a newer build of the MSI replaces the old install automatically.

## How it stays safe
- **Backs up before every change.** The original registry value, service start type, scheduled task or power
  setting is saved to `C:\ProgramData\NovaOptimizer\backup.json`, and **Revert** puts back exactly that.
- **Only reverts what Nova applied.** Settings made by you or by another optimizer are never touched.
- **Restore point prompt** before your first apply.
- **Risk labels** (LOW / MED / HIGH, ⚠). Risky tweaks explain what they do and ask before applying.
- **Log** of every apply/revert/run in `C:\ProgramData\NovaOptimizer\log.txt`. Uninstalling keeps it and the backups.

## Rebuild
```powershell
.\build.ps1
```
Uses the C# compiler built into Windows (.NET Framework 4.8) and Windows' own `msi.dll`, so you don't need
Visual Studio or WiX. You do need Node.js, but only to export `src\catalog.js` to JSON.

## Files
- `src\catalog.js` – every tweak (title, description, risk, exact actions). Edit this to add or remove tweaks.
- `src\engine.ps1` – applies / reverts tweaks and keeps the backups.
- `src\NovaOptimizer.cs` – the app.
- `installer\MsiBuilder.cs` – builds the MSI, its dialogs and the icon/artwork.
