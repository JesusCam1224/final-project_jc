# Living Room Tic-Tac-Toe

A local two-player tic-tac-toe game with a tropical beach atmosphere: textured sand, a curved foamy shoreline, turquoise water, sculpted palm trees, a clouded sky, warm sunlight, and the glowing game board. The scenery uses custom meshes and procedurally generated textures rather than block-shaped props or downloaded images.

On PC, the game renders a complete beach sky and environment. HoloLens keeps its see-through camera so the real room remains visible; virtual sand, palms, and shoreline appear around the board, but the app does not replace the real-world view with a fully virtual beach.

## Open and play

1. Install Unity **2022.3 LTS** using Unity Hub. For HoloLens builds, also install **Universal Windows Platform Build Support** (including IL2CPP).
2. Open this folder as a Unity project and allow Unity Package Manager to install the OpenXR package.
3. Unity creates `Assets/Scenes/LivingRoomTicTacToe.unity` on its first editor load and adds it to the build settings. If the editor skipped first-run setup, choose **Tools > Living Room Tic-Tac-Toe > Create Game Scene**.
4. Open the generated scene and press **Play**.

At launch, choose **LOCAL** to take turns with another person, or **PLAYER VS BOT** to play X against the bot's O. The bot looks ahead for strong moves and usually blocks threats, but sometimes picks its next-best move so it is challenging without being unbeatable. On HoloLens 2, aim your head at a button or square and hold until the progress ring completes; an air tap also selects it. **NEW ROUND** starts the next round, and **BACK TO MENU** returns to the start screen.

In the Unity Editor, click **LOCAL** or **PLAYER VS BOT**, then click the squares to play; press **R** to start a new round. The highlighted square and click now use the same pointer ray. Keep the **Game** tab focused while clicking.

## Build for HoloLens 2

1. In Unity Hub, confirm that **Universal Windows Platform Build Support** is installed for your Unity 2022.3 editor.
2. In **File > Build Settings**, select **Universal Windows Platform** and choose **Switch Platform**. Set **Target Device** to **HoloLens**, **Architecture** to **ARM64**, and **Build Type** to **D3D Project**. In **Edit > Project Settings > Player > Other Settings**, choose **IL2CPP** as the scripting backend.
3. In **Edit > Project Settings > XR Plug-in Management**, open the **UWP** tab and enable **OpenXR**. The project setup enables the **Microsoft HoloLens** OpenXR feature group when the feature is available; confirm it is enabled in the UWP OpenXR feature settings and apply any project-setting fixes Unity reports.
4. This offline game does not need the **InternetClient**, **SpatialPerception**, eye-tracking, or hand-tracking capabilities. Leave those capabilities disabled.
5. Add the generated game scene to the UWP build, choose **Build**, and open the resulting Visual Studio solution. Deploy the **ARM64** app to the HoloLens 2 from Visual Studio.

The lightweight holographic beach scenery and game board are placed in front of the player at launch. They do not scan, alter, or persistently anchor to the physical room. Gaze-and-dwell is the primary HoloLens selection method, so the complete game remains playable even if air-tap recognition is unavailable on a particular OpenXR configuration.

## HoloLens-friendly design

- One-time scene construction with lightweight scrolling water texture; no per-frame scene creation.
- Head-gaze-directed ray selection with a visible dwell-progress ring and generous square hit targets; no eye tracking is required.
- XR head-pose tracking, a transparent camera background, and HoloLens transparent swapchain for mixed-reality viewing.
- Optional Windows air-tap input, plus mouse/touch input for Editor and device testing.
- Procedurally textured beach surfaces, custom palm meshes, shared materials, and no real-time shadows to keep rendering lightweight.
- Local two-player or unbeatable bot play, win/draw detection, winning-line highlights, and round scores.
