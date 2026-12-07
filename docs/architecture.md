# Architecture

How StreetVoyager is put together, from a driving log to the street you walk through. GitHub draws the diagrams
(Mermaid). For a list of every file, see [repo-structure.md](repo-structure.md).

## 1. The big picture

Three stages. Each stage reads only the files the stage before it writes, so supporting a new reconstruction
method or dataset only needs a new exporter.

```mermaid
flowchart LR
    subgraph GPU["GPU machine (Linux)"]
        D[("Driving log<br/>Waymo · nuScenes")] --> R["Reconstruction<br/>Street Gaussians · DriveStudio ·<br/>Asset Harvester"]
        R --> E["Exporter<br/><code>exporters/</code>"]
    end
    subgraph ANY["Any machine (Python)"]
        P["<b>streetvoyager</b> CLI<br/>prepare · cleanup · car-library"]
    end
    subgraph WIN["Windows PC (Unity)"]
        I["Editor tools<br/>SceneImporter · StartScreenBuilder ·<br/>CarLibraryImporter"] --> U["Unity scenes"] --> X["StreetVoyager.exe<br/>Quest over Link"]
    end
    E -- "PLYs + tracks.json<br/>+ ego.json + sky" --> P
    P -- "scene folder<br/>(scene.json)" --> I
```

| Stage | Knows about | Writes |
|---|---|---|
| **Exporters** (`exporters/`) | One reconstruction method each | 3DGS PLYs (background + one per vehicle), `tracks.json`, `ego.json`, a sky image |
| **Pipeline** (`pipeline/`) | Only PLYs and JSON, nothing method-specific | A clean scene folder described by `scene.json` ([scene-format.md](scene-format.md)) |
| **Unity package** (`unity/com.streetvoyager.viewer/`) | Only `scene.json`, nothing dataset-specific | Playable VR scenes and the Windows app |

## 2. Inside the app

The Unity package has two code modules: **Runtime** (the app) and **Editor** (tools that build scenes inside the
Unity editor). Runtime is split into folders by job:

```mermaid
flowchart TB
    subgraph START["Start screen scene"]
        SS["<b>Menus</b><br/>StartScreen · SettingsPanel ·<br/>StreetCatalog"]
    end
    subgraph STREET["Street scene (one per reconstruction)"]
        HM["<b>Menus</b><br/>HomeMenu"]
        TP["<b>Playback</b><br/>TrackPlayer · TimeControls"]
        CE["<b>Editing</b><br/>CarEditor · CarAddMenu ·<br/>CarEditMenu · CarPlacement"]
        VM["<b>Views</b><br/>ViewModeController · TabletopView ·<br/>BirdsEyeCamera · EgoCar"]
        VE["<b>Vehicle</b><br/>SimpleCabin · CarBody · EgoDrive"]
        CA["<b>Capture</b><br/>CameraRig · RigCapture"]
        MV["<b>Movement</b><br/>SceneBounds · VerticalMove · DesktopFly"]
    end
    subgraph SHARED["Shared"]
        CO["<b>Core</b><br/>Session · UserSettings ·<br/>StreetVoyagerConfig"]
        UI["<b>UI</b><br/>UiKit · UiPanel · UiButton ·<br/>UiPointer · UiFeedback · Theme"]
        PR["<b>Presentation</b><br/>RenderQuality · ScreenFade ·<br/>SpectatorView"]
        ON["<b>Onboarding</b><br/>HintSystem · ControlsCard"]
    end
    SS -- "Session.Open" --> STREET
    HM --> TP & VM & CE & CA
    CE --> TP
    VM --> VE
    VM --> TP
    CA --> VM
    START & STREET --> SHARED
```

| Folder | Responsibility |
|---|---|
| **Core** | What carries between scenes (`Session`), the user's saved choices (`UserSettings`) and the app defaults (`StreetVoyagerConfig`) |
| **Playback** | The scene clock and every vehicle's motion: recorded tracks plus the user's edits |
| **Views** | Walk, Driver, Drone and Tabletop; the recording car seen from outside; the top view on the car's screen |
| **Editing** | Edit mode: selecting, dragging, adding and changing cars, and the two edit panels |
| **Vehicle** | The car interior you sit in, the recording car's outside body, and driving it yourself |
| **Capture** | The virtual surround-camera rig and the snapshot / clip capture with labels |
| **Menus** | The start screen, its settings, and the in-street Home menu |
| **Movement** | Walking limits, up / down, speed presets, and mouse-and-keyboard flying |
| **Presentation** | Splat render quality presets, fades between scenes, and the monitor's spectator view |
| **Onboarding** | First-time tips and the controls card |
| **UI** | A small kit that builds every panel, button and label in code |

### What the importer builds

`SceneImporter` turns a scene folder into a Unity scene: one GameObject per splat file under a `StreetScene` root
(each with a `GaussianSplatRenderer` and a `SplatObject` marker), the sky, the VR rig from the XR Interaction Toolkit
Starter Assets (or a desktop camera without them), and the street-scene components above.

## 3. Scene flow

```mermaid
sequenceDiagram
    actor U as User
    participant S as Start screen
    participant F as ScreenFade
    participant N as Street scene
    U->>S: choose a street in Settings, press Play
    S->>F: fade to black
    S->>N: Session.Open(scene)
    F->>N: fade in
    N->>U: traffic plays, Home menu open
    U->>N: Home menu → Start → Leave
    N->>S: Session.BackToStart()
```

## 4. Traffic and edits

`TrackPlayer` owns the scene clock. Each frame it places every vehicle from its recorded track, or, for an edited
vehicle, from its edits. An edit (moving, turning, changing speed, parking) applies **from the frame it was made**:
the rest of the path is re-anchored at the new pose, and the motion before that frame stays as recorded. Rewinding
therefore still shows the original drive, and replaying shows the edited one. An added car dropped near the
recorded drive drives along it at a set speed; dropped elsewhere, it is parked.

The recording car is a car in `TrackPlayer` too (marked as the ego car). Moving it moves its whole drive, and the
Driver view, the camera rig and the top-view screen follow it. It can be moved but not deleted or copied.

## 5. Capture

`CameraRig` loads a camera layout (`Resources/StreetVoyager/Rigs/*.json`: real nuScenes calibration, the published
Waymo layout, or an 8-camera example) and converts it to Unity cameras with exact intrinsics. `RigCapture` steps the
traffic frame by frame, renders every camera at full resolution, and writes images, calibration, ego pose and a 3D
box per vehicle in a nuScenes-style layout ([capture-format.md](capture-format.md)). Edited and added cars are
labelled exactly like recorded ones.

## 6. Design notes

- **Render order.** The background draws first (order 0) and vehicles after it (order 1). The splat renderer sorts
  splats only within one renderer, so vehicles must draw after the background.
- **Speed.** The renderer sorts every splat each frame, hidden or not, so only splats removed from the file make it
  faster. That is why `streetvoyager prepare` trims splats high above the street, and why a street can have copies at
  several detail levels (shown as one card on the start screen). `RenderQuality` presets set the splat quality and
  eye resolution for laptop or desktop GPUs.
- **No asset files to license.** Menus, icons, sounds, the car interior and the recording car's body are made in
  code at runtime. The only bundled assets are two fonts and the logo ([../NOTICE.md](../NOTICE.md)).
- **Comfort.** The view never moves on its own; every camera move is started by the user.
- **Configuration in layers.** Code defaults, then an optional `StreetVoyagerConfig` asset, then an optional
  `streetvoyager.json` next to the app. The user's own choices (`UserSettings`) start from these.
- **Editor-only test tools.** `Editor/Dev/EditorBridge` lets scripts drive the open editor (import, play, press
  buttons, take screenshots, build) through JSON files; `tools/build/unity-command.ps1` sends the commands. It is
  never part of the built app.
