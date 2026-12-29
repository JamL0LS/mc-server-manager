# Step 04: release
Job: write the release notes and hand over the release.

## Read
| file | which part | why |
|---|---|---|
| ../03-test/output/test-report.md | all | whether it is ready |
| ../02-build/output/changes.md | all | what is new |
| ../../src/ServerManager.App/ServerManager.App.csproj | `<Version>` | the release number |
| ../../.github/workflows/release.yml | all | how the release is made |

## Do
1. Stop if a test failed or the PC list has not been tried.
2. Write what is new, in words a player understands.
3. Check that the change is merged into `main`. The release is built from there.
4. Ask the owner to run it on GitHub: Actions > Release > Run workflow, on `main`.
   It runs the tests, builds the .exe and publishes it under the version number.
5. The workflow writes its own notes. Give the owner this text to paste into the release.

## Check
- Does the version in the notes match `<Version>`?
- Is that version not released yet?
- Is every change in the notes also in `changes.md`?

## Write
output/release-notes.md
