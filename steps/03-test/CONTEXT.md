# Step 03: test
Job: find out if the change works, and say what still needs a try on a real PC.

## Read
| file | which part | why |
|---|---|---|
| ../02-build/output/changes.md | all | what changed |
| ../01-plan/output/plan.md | how to check it | what "works" means |
| the files in ../../tests/ServerManager.Tests/ that match | the tests for the changed code | to see what is covered |

## Do
1. From the project root, run `dotnet test`.
2. If a test fails, write down its name and error. The fix belongs in step 02.
3. Go through the plan's checks and mark each one yes, no or not tested.
4. Write a short list to try on a Windows PC: UI, real downloads, starting a server.
   Use a new test server for it, never an existing server folder.

## Check
- Does the report give the number of passed and failed tests from a real run?
- Is everything that was not tested listed as not tested?
- Can each item on the PC list be done without reading the code?

## Write
output/test-report.md
