Instructions from chatGPT on how to run the code from Visual Studio if you don't want to use the executable:

# Tabletop Map + Dice Roller (WPF, .NET 8)

## Prereqs
- Windows 10/11
- Visual Studio 2022 (or newer), with the **.NET Desktop Development** workload (Community edition is fine)
- .NET SDK 8.0 (VS installer can add this)

## Open the project
- Double-click `TabletopMap.sln` (preferred), or
- File → Open → Project/Solution… and select `TabletopMap.sln` or `TabletopMap/TabletopMap.csproj`

## Build & Run (Debug)
- In Visual Studio, choose **Debug** configuration
- Press **F5** (or click **Start**) to run

## Publish (optional)
- Switch to **Release** configuration
- Right-click project → **Publish…** → **Folder**
- Set **Deployment mode**: *Self-contained*, **Target runtime**: *win-x64*, **Produce single file**: *Yes*, **Trimming**: *Off*
- Click **Publish**. The exe will be in `bin\Release\net8.0-windows\publish\`

## Notes
- Map images / token textures are selected at runtime; they are **not** bundled.
- Save files are JSON and portable.
- If you see an error about WPF/WindowsDesktop targeting pack, install the **.NET Desktop Development** workload in Visual Studio.
- If the app compiles but you don’t see textures:
  - Ensure the image files exist on disk
  - Try square textures for units; props accept any image but may be letterboxed/fit per their context-menu setting