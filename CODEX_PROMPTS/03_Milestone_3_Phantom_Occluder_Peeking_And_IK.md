Read `AGENTS.md` and inspect the existing Milestone 1–2 codebase.

Now execute **Milestone 3 ONLY** (2.5D Phantom Window Depth Occluder Shader, Behind-Window Peeking + Front-Paw Border Grip, Limb Contact IK, & Cross-Window Parabolic Jumping):

1. Implement `shaders/phantom_occluder.gdshader` and `PhantomOccluderManager.cs`:
   - Keep our fixed `420x420` window Topmost; map tracked desktop windows front-to-back to virtual depth planes `Z_k = -k * 0.8f` and transform overlapping foreground window rects (`j <= target`) into our pet window's local camera coordinates.
   - Render pooled phantom quads at `render_priority = -10` with `depth_draw_always`, Win11 rounded-corner 2D Box SDF corner discard, transparent `ALPHA = 0.0` cutout for behind-window character pixels (`Z < Z_j`), and subtle `rgba(0, 0, 0, 0.22)` Contact AO shadow strictly beneath front paws positioned in front of the window plane (`Z > Z_k`).
   - Also enable taskbar depth occlusion mode (allowing front paws to rest in front of the taskbar edge while hind/lower regions behind the taskbar depth plane are cleanly occluded).
   - Update `PassthroughController.cs` so depth-occluded body parts behind a window are excluded from the interactive polygon, letting clicks inside the software window pass straight through while clicks on the peeking head or front gripping paws remain interactive.
2. Implement `PeekBehindWindow` behavior (hiding torso at `Z = Z_k - 0.25f` behind an open window, peeking head out past the top or side edge to watch the user/cursor, while gripping the front border at `Z = Z_k + 0.12f`, and ducking back shyly when poked).
3. Implement data-driven `LimbIkController.cs` using Godot 4 `SkeletonModifier3D` / Two-Bone IK (or FABRIK) from `config/rig_profile.json` so feet plant flush on window ledges without hovering and hands/paws lock accurately onto window borders during climbing and peeking.
4. Implement `PlatformNavGraph.cs` (with xUnit ballistic trajectory & obstacle-clearance tests) enabling smooth parabolic jumping between different windows and the taskbar.
5. Run `dotnet build` and `dotnet test`, verify clean shader compilation, and stop for my live verification before Milestone 4.
