Read `AGENTS.md` and inspect the existing Milestone 1–3 codebase.

Now execute **Milestone 4 ONLY** (Autonomous Utility AI Personality, 4-Tier Dynamic Frame Scheduler, State Persistence, Extension Event Bus, & Standalone Windows Packaging):

1. Implement `UtilityBrain.cs` (evaluated at 10 Hz, with xUnit tests) featuring a persistent 8-trait personality seed and internal drives (Energy, Curiosity, Playfulness, Comfort) that autonomously score actions: patrolling the taskbar, jumping across windows, climbing active editor borders, sneaking behind background windows to peek at the cursor, sitting/resting, and curling up to sleep on quiet windows.
2. Implement `DynamicFrameScheduler.cs` smoothly throttling target FPS across `60 FPS` (active motion/drag/window move), `24 FPS` (idle breathing), `10 FPS` (sleeping), and `0 FPS` (hidden / screen locked / fullscreen game running) to minimize idle CPU/GPU usage.
3. Implement atomic JSON persistence (`user://pet_state.json`) saving personality seed, monitor & anchor position recovery across display/DPI changes, user tray preferences, and Windows startup toggle.
4. Finalize clean `ICompanionEventBus` hooks (for future stats, feeding, and external AI/voice companion IPC without coupling) and create `scripts/export_windows.ps1` + `README_BUILD.md` to build and package a standalone portable Windows x64 `.exe` release in one command.
5. Run full `dotnet build` and `dotnet test`, verify all unit tests pass, and provide final build & packaging instructions.
