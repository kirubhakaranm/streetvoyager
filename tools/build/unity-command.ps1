# Send a command to an open Unity editor (StreetVoyager EditorBridge) and wait for the result.
#   .\tools\build\unity-command.ps1 -Project .\unity\StreetVoyagerProject -Command ping
#   .\tools\build\unity-command.ps1 -Project .\unity\StreetVoyagerProject -Command refresh
#   .\tools\build\unity-command.ps1 -Project .\unity\StreetVoyagerProject -Command import -SceneFolder .\scenes\waymo_002 -Play
#   .\tools\build\unity-command.ps1 -Project .\unity\StreetVoyagerProject -Command open -Scene Assets/StreetVoyagerScenes/x/x.unity
#   .\tools\build\unity-command.ps1 -Project .\unity\StreetVoyagerProject -Command view -Arg Driver      (in play mode; cabin -Arg 1 picks the car interior)
#   .\tools\build\unity-command.ps1 -Project .\unity\StreetVoyagerProject -Command start-screen -Arg waymo_002_lite,parking_0916_v2
#   .\tools\build\unity-command.ps1 -Project .\unity\StreetVoyagerProject -Command build-player -Arg C:\builds\StreetVoyager\StreetVoyager.exe -TimeoutSec 3600
# Commands: ping, refresh, import, open, play, stop, save, stats, focus-game, maximize-game, restore-layout, view, cabin,
#           start-screen, build-player. Exit code 1 if the command failed or timed out.
param(
    [Parameter(Mandatory)] [string]$Project,
    [Parameter(Mandatory)] [ValidateSet("ping", "time", "refresh", "import", "open", "play", "stop", "save", "stats", "focus-game", "maximize-game", "restore-layout", "view", "cabin", "crop", "back-to-start", "where", "goto", "setting", "look", "cabin-parts", "car-library", "car-thumbs", "edit", "add-car", "diag-cars", "controller-test", "start", "settings", "drive", "capture", "screenshot", "render-preset", "hide-object", "start-screen", "build-player", "menus-hide", "ego-test")] [string]$Command,
    [string]$Arg = "",
    [string]$SceneFolder = "",
    [string]$Scene = "",
    [string]$Quality = "Medium",
    [string]$RenderPreset = "",
    [switch]$Play,
    [switch]$Force,
    [switch]$DiscardChanges,
    [switch]$ComfortVignette,
    [int]$TimeoutSec = 600
)
$ErrorActionPreference = "Stop"
$bridge = Join-Path (Resolve-Path $Project).Path "Library\StreetVoyagerBridge"
if (-not (Test-Path "$bridge\inbox")) { throw "No bridge in $Project. Is the project open in the editor with com.streetvoyager.viewer installed?" }

function Send($cmd) {
    $id = "{0:yyyyMMdd_HHmmss_fff}_{1}" -f (Get-Date), $cmd.command
    $cmd.id = $id
    $json = $cmd | ConvertTo-Json -Compress
    [IO.File]::WriteAllText("$bridge\inbox\$id.tmp", $json)
    Move-Item "$bridge\inbox\$id.tmp" "$bridge\inbox\$id.json"
    $out = "$bridge\outbox\$id.json"
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    while (-not (Test-Path $out)) {
        if ((Get-Date) -gt $deadline) { Write-Output "timeout: the editor did not answer (busy, a modal dialog open, or not running)"; exit 1 }
        Start-Sleep -Milliseconds 500
    }
    Start-Sleep -Milliseconds 100
    $r = Get-Content $out -Raw | ConvertFrom-Json
    Remove-Item $out
    return $r
}

$cmd = [ordered]@{ id = ""; command = $Command; quality = $Quality; renderPreset = $RenderPreset
                   play = [bool]$Play; force = [bool]$Force; discardChanges = [bool]$DiscardChanges
                   comfortVignette = [bool]$ComfortVignette; arg = $Arg }
if ($SceneFolder) { $cmd.sceneFolder = (Resolve-Path $SceneFolder).Path }
if ($Scene) { $cmd.scene = $Scene }
$r = Send $cmd
if ($Command -eq "refresh" -and $r.ok) {
    # the ping waits in the queue until compiling and the domain reload are done
    $p = Send ([ordered]@{ id = ""; command = "ping" })
    $r.message += "; " + $p.message
}
Write-Output ("{0}: {1}" -f ($(if ($r.ok) { "OK" } else { "FAILED" }), $r.message))
if ($r.log) { Write-Output $r.log }
if (-not $r.ok) { exit 1 }
