# Changes: lag finder and plain-English console (v0.8.1)
- Lag finder page: "Find the cause" records 10 seconds with `/perf start`, names one main job, offers one button (lower simulation or view distance, or open Datapacks), then lists smaller jobs.
- Console and old logs: common errors get a line saying what they mean and what to do.
- New: `Core/LagProfile.cs`, `Core/LogExplain.cs`, `tests/LagTests.cs`. Edited: `ViewModels.cs`, `Pages.cs`, `LogView.cs`, the csproj version.
