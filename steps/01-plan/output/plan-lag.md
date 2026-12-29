# Lag finder and plain-English console (ideas 22 and 44)

Goal: say in plain words what is slowing a server, and what console errors mean.

Changes:
- `Core/LagProfile.cs` (new): read Minecraft's own `/perf start` result and rank the jobs.
- `Core/LogExplain.cs` (new): plain words and a fix for common console lines.
- `App/ViewModels.cs`: run the recording. `App/Pages.cs` (LagPage): one cause, one button.
- `App/LogView.cs`: explanation under the line.

Spark is not used: it has no Vanilla build, and `/perf` needs nothing installed.

Could break: the fix button rewrites one line of server.properties.

Checks: cause is named after "Find the cause" (yes/no); explained lines show help (yes/no); chat is never explained (yes/no).

Left out: Calcite (it has no profiler), memory as a cause, a fix for datapack or save load.
