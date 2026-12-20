Read `AGENTS.md` and inspect the completed Milestone 1 codebase.

Now execute **Milestone 2 ONLY** (Win32/DWM Event-Driven Desktop Perception, Visible Ledge/Wall Extraction, Window Walking/Climbing, Anchor Follow, & Loss-of-Support Gravity):

1. Implement `IDesktopPlatformBridge` and `Win32DwmBridge.cs`:
   - `SetWinEventHook` (`WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS`) for `LOCATIONCHANGE`, `FOREGROUND`, `REORDER`, `MINIMIZESTART/END`, `DESTROY`, and `HIDE`, backed by a 3 Hz `EnumWindows` reconciliation pass.
   - Strict `DwmGetWindowAttribute` querying `DWMWA_EXTENDED_FRAME_BOUNDS` (eliminating ~7px invisible resize borders), `DWMWA_WINDOW_CORNER_PREFERENCE`, and filtering out `DWMWA_CLOAKED != 0` suspended UWP windows, minimized/hidden windows, tooltips, `Progman`/`WorkerW`, and our own HWND.
   - `PerMonitorV2` Virtual Screen physical pixel normalization across multiple monitors, primary & secondary taskbar tracking (`Shell_TrayWnd`, `Shell_SecondaryTrayWnd`, `ABM_GETTASKBARPOS`), and smart fullscreen game auto-hide (distinguishing maximized normal windows `WS_MAXIMIZE` from true fullscreen games/presentations).
2. Implement `IntervalSubtractor.cs` and `DesktopTopologyBuilder.cs` with comprehensive xUnit tests covering overlapping multi-window Z-order cases so only truly visible, unoccluded window top segments become `WalkableLedge` platforms and exposed vertical sides become `ClimbableWall` segments (isolated on Physics Layer 2 away from mouse picking on Layer 1).
3. Extend character locomotion and physics so the pet can walk/run/sit along taskbar and software window top ledges, climb vertical window borders and pull up onto the top ledge, smoothly translate in both X and Y with body-lean inertia when its anchored window is dragged, and immediately detach into a surprised gravity fall inheriting window velocity when the window is violently shaken, minimized, or closed.
4. Run `dotnet build` and `dotnet test`, ensure zero regressions in Milestone 1 drag/throw/passthrough, and stop for my live desktop verification before Milestone 3.
