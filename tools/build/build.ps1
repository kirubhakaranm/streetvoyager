# Import a scene folder into a Unity project and (optionally) build a player, without opening the editor.
#   .\tools\build\build.ps1 -Project .\unity\StreetVoyagerProject -Scene .\scenes\waymo_002 [-Player C:\builds\StreetVoyager\StreetVoyager.exe] [-Quality Medium]
param(
    [Parameter(Mandatory)] [string]$Project,
    [Parameter(Mandatory)] [string]$Scene,
    [string]$Player = "",
    [string]$Quality = "Medium",
    [string]$Unity = "C:\Program Files\Unity\Hub\Editor\2022.3.62f3\Editor\Unity.exe"
)
$ErrorActionPreference = "Stop"
$unityArgs = @("-batchmode", "-nographics", "-projectPath", $Project, "-logFile", "-",
          "-executeMethod", "StreetVoyager.Editor.SceneImporter.Batch",
          "-sceneFolder", (Resolve-Path $Scene).Path, "-quality", $Quality)
if ($Player) { $unityArgs += @("-buildPlayer", $Player) }
$unityArgs += "-quit"
& $Unity @unityArgs | Out-Host
if ($LASTEXITCODE -ne 0) { throw "Unity exited with $LASTEXITCODE" }
