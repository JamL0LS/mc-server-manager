# Step 02: build
Job: make the change that the plan describes.

## Read
| file | which part | why |
|---|---|---|
| ../01-plan/output/plan.md | all | what to change |
| the files in ../../src/ that the plan names | all | the code to change |
| ../../src/ServerManager.App/ServerManager.App.csproj | `<Version>` | the version to raise |

## Do
1. Make the change in the files the plan names.
2. Add or update a test in `../../tests/ServerManager.Tests/` for new logic in Core.
3. Raise `<Version>`. The app's updater and the release tag both use it.
4. From the project root, run `dotnet build src/ServerManager.App`.
5. List the changed files, the new version and anything that differs from the plan.

## Check
- Does the build finish without errors?
- Is `<Version>` higher than before?
- Is every point of the plan done, or listed as not done?

## Write
output/changes.md (the code itself goes in ../../src/ and ../../tests/)
