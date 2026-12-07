# Repository structure

Every folder and file, with what it is for. Unity's `.meta` files (one beside each asset, used by Unity to track
it) are left out. How the parts work together: [architecture.md](architecture.md).

```
streetvoyager/
├── README.md                    what StreetVoyager is, videos, features
├── LICENSE                      MIT licence
├── NOTICE.md                    third-party material and data licences
├── .editorconfig                same formatting in every editor
├── .gitattributes               line endings and binary file rules
├── .gitignore                   keeps data, builds and caches out of git
├── ruff.toml                    Python style checker settings
│
├── docs/
│   ├── getting-started.md       install, import a scene, controls, build
│   ├── architecture.md          how the pipeline and app fit together
│   ├── repo-structure.md        this file
│   ├── scene-format.md          the scene folder: pipeline → Unity
│   ├── capture-format.md        what a camera capture contains
│   └── media/demo-thumbnail.jpg picture for the demo video link
│
├── scenes/                      scene folders go here (not in git)
│   └── example/scene.json       an example scene manifest
│
├── third_party/unity-gaussian-splatting-patches/   applied in getting-started step 1
│   ├── LICENSE.md               the renderer's MIT licence, which the patches keep
│   ├── 0001-composite-skip-empty-pixels.patch    no black holes where no splat is drawn
│   └── 0002-respect-camera-culling-mask.patch    cameras can leave splat objects out
│
├── exporters/                   reconstruction → PLYs (run on the GPU machine)
│   ├── README.md                every exporter: how to run it
│   ├── common/splat_io.py       shared PLY writing, conversion to Unity
│   ├── street_gaussians/        Waymo scenes
│   │   ├── export.py            Street Gaussians model → PLYs + tracks
│   │   └── configs/
│   │       ├── waymo_train_002_full.yaml   training config for Waymo scene 002
│   │       └── LICENSE-street_gaussians.md the licence of the config it is based on
│   ├── drivestudio/             nuScenes scenes
│   │   ├── run_scene.sh         preprocess, train and export one scene
│   │   ├── export.py            DriveStudio / OmniRe model → PLYs + tracks
│   │   ├── sky_masks.py         sky masks for training
│   │   └── nuscenes_static.py   lists parked vehicles for `stabilize`
│   └── asset_harvester/
│       ├── make_crops.py        one photo per vehicle, for Asset Harvester
│       └── run.sh               runs NVIDIA Asset Harvester on the photos
│
├── pipeline/                    export → scene folder (Python, any OS)
│   ├── README.md                the `streetvoyager` command and its steps
│   ├── pyproject.toml           package settings and dependencies
│   ├── tests/test_pipeline.py   automated tests
│   └── src/streetvoyager/
│       ├── __init__.py          marks the Python package
│       ├── cli.py               the `streetvoyager` command
│       ├── prepare.py           the whole pipeline in one command
│       ├── ingest.py            PLYs → scene folder
│       ├── scene_manifest.py    reads, writes and checks scene.json
│       ├── ply_io.py            fast PLY reading and writing
│       ├── road.py              removes haze floating over the road
│       ├── trim.py              drops splats high above the street
│       ├── prune.py             drops faint or distant splats
│       ├── tracks.py            steadier vehicle tracks
│       ├── ego.py               the recording car's path (ego.json)
│       ├── sky.py               fills in the 360° sky
│       ├── car_fit.py           fits library cars to real-world scale
│       └── cleanup.py           removes hand-marked floaters and objects
│
├── tools/
│   ├── build/
│   │   ├── build.ps1            import a scene and build, editor closed (Windows)
│   │   ├── build.sh             the same on macOS / Linux
│   │   └── unity-command.ps1    sends commands to the open editor (EditorBridge)
│   ├── datasets/
│   │   └── pack_nuscenes_scene.py   packs one nuScenes scene for upload
│   ├── diagnostics/
│   │   └── check_boxes.py       draws a capture's 3D boxes on its images
│   └── setup/runpod/
│       ├── README.md            cloud GPU setup and tips
│       ├── setup-street-gaussians.sh   installs Street Gaussians
│       ├── setup-drivestudio.sh        installs DriveStudio / OmniRe
│       ├── setup-asset-harvester.sh    installs NVIDIA Asset Harvester
│       └── env-archive.sh       saves / restores a built environment
│
└── unity/
    ├── StreetVoyagerProject/    the Unity project to open
    │   ├── Packages/manifest.json   Unity packages, including the viewer and the renderer
    │   ├── ProjectSettings/     Unity's project settings (graphics, input, quality, XR, ...)
    │   └── Assets/XR, Assets/XRI    OpenXR and XR Interaction Toolkit settings
    │
    └── com.streetvoyager.viewer/    the app, as a Unity package
        ├── package.json             package name, version, dependencies
        ├── Editor/                  tools that run only inside the Unity editor
        │   ├── StreetVoyager.Editor.asmdef   editor code module
        │   ├── SceneImporter.cs     scene folder → playable Unity scene
        │   ├── StartScreenBuilder.cs    start screen with street previews
        │   ├── CarLibraryImporter.cs    car library and Add menu pictures
        │   └── Dev/
        │       ├── EditorBridge.cs              drives the open editor from scripts (testing)
        │       └── EditorBridge.Diagnostics.cs  measurements and reports for testing
        └── Runtime/                 the app itself
            ├── StreetVoyager.Runtime.asmdef   app code module
            ├── Core/
            │   ├── Session.cs           which street is open, back to start
            │   ├── SplatObject.cs       marks each splat object in a scene
            │   ├── StreetVoyagerConfig.cs   app defaults, overridable by a JSON file
            │   └── UserSettings.cs      the user's choices, saved between runs
            ├── Playback/
            │   ├── TrackPlayer.cs       scene clock, moves vehicles along tracks
            │   ├── TrackPlayer.Edits.cs     moving, adding and deleting vehicles
            │   ├── TrackPlayer.Paths.cs     where a vehicle is at any frame
            │   └── TimeControls.cs      pause, rewind, fast-forward, replay
            ├── Views/
            │   ├── ViewModeController.cs    switches Walk, Driver, Drone, Tabletop
            │   ├── TabletopView.cs      the street as a miniature on a table
            │   ├── BirdsEyeCamera.cs    top view for the car's screen
            │   ├── BevCarIcon.cs        the car's icon on that screen
            │   ├── DriverCabins.cs      chooses and loads the car interior
            │   ├── EgoCar.cs            the recording car seen from outside
            │   ├── EgoPath.cs           reads the recording car's path
            │   └── ViewOverlay.cs       view name and hint overlay
            ├── Editing/
            │   ├── CarEditor.cs         edit mode, connects the parts below
            │   ├── CarEditorInput.cs    controller and mouse input for editing
            │   ├── CarSelection.cs      highlight around the selected car
            │   ├── CarPlacement.cs      drops cars onto the road
            │   ├── CarEditMenu.cs       panel: speed, move, turn, copy, delete
            │   ├── CarAddMenu.cs        panel: pick a car to add, with pictures
            │   ├── CarLibrary.cs        the library of complete cars
            │   └── CarEditor.Testing.cs hooks the editor test tools call
            ├── Vehicle/
            │   ├── SimpleCabin.cs       the car interior, built in code
            │   ├── CarInterior.cs       list of interiors (add your own models)
            │   ├── CarBody.cs           the recording car's outside body
            │   └── EgoDrive.cs          drive the recording car yourself
            ├── Capture/
            │   ├── CameraRig.cs         the car's surround cameras
            │   ├── RigCapture.cs        snapshot and clip capture
            │   ├── RigCapture.Json.cs   writes calibration, poses and boxes
            │   ├── RigCapture.Cones.cs  shows each camera's view on the car
            │   └── RigCapture.Viewer.cs shows a capture in VR
            ├── Menus/
            │   ├── StartScreen.cs       first screen: street card, Play, Settings
            │   ├── SettingsPanel.cs     street, detail, start view, tips, spectator
            │   ├── StreetCatalog.cs     the streets available to play
            │   └── HomeMenu.cs          the main menu inside a street
            ├── Movement/
            │   ├── SceneBounds.cs       keeps you where the scene exists
            │   ├── SpeedPresets.cs      walking speed steps
            │   ├── VerticalMove.cs      moving up and down
            │   └── DesktopFly.cs        mouse and keyboard without a headset
            ├── Presentation/
            │   ├── RenderQuality.cs     splat quality presets (laptop, desktop)
            │   ├── ScreenFade.cs        fade between scenes
            │   └── SpectatorView.cs     steady view on the monitor for onlookers
            ├── Onboarding/
            │   ├── HintSystem.cs        short first-time tips
            │   ├── ControllerHint.cs    highlights buttons on the controllers
            │   └── ControlsCard.cs      the controls cheat sheet
            ├── UI/
            │   ├── UiKit.cs             builds panels, buttons and labels
            │   ├── UiPanel.cs           a floating panel in the world
            │   ├── UiButton.cs          button look and states
            │   ├── UiPointer.cs         controller and mouse pointer
            │   ├── UiFeedback.cs        click sounds and vibration
            │   └── Theme.cs             colours and font sizes
            └── Resources/StreetVoyager/
                ├── Brand/wordmark.png   the STREET VOYAGER logo
                ├── Fonts/SVDisplay-Bold.ttf, OFL.txt    logo font and its licence
                ├── Icons/MaterialIcons-Regular.ttf, LICENSE.txt   button icons and their licence
                ├── NOTICE.md            credits for the fonts and icons
                ├── Rigs/nuscenes_6cam.json, waymo_5cam.json, tesla_8cam.json   camera layouts (nuScenes: CC BY-NC-SA)
                └── Shaders/             car interior, windows, floor, fade, menus on top, controllers
```

Not in git, made on each machine: `deps/` (the splat renderer), `scenes/<name>/` (scene data), the Unity project's
`Library/` and imported scenes, and `builds/`.
