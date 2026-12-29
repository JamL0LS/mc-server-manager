# Test report: nightly builds
`dotnet test`: 149 passed, 0 failed. Windows publish with `-p:Version=0.9.7.1` succeeded.

Not tested: the workflow on GitHub (needs the `nightly` branch), the Settings row on screen, an update on Windows.

On the PC:
1. Run the first nightly .exe. Settings shows its version with four numbers and "Nightly builds" ticked.
2. After the next nightly is published, restart the app: it offers it. Update.
3. Untick "Nightly builds", press Check now: the nightly is not offered.
