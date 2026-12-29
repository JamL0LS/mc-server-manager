# Step 01: plan
Job: turn one request into a plan that names the files to change.

## Read
| file | which part | why |
|---|---|---|
| the request | all | what to build or fix |
| ../../src/ | file names only | to find the files the change touches |
| the source files that match | the parts the request touches | to check the plan fits the code |

## Do
1. Write the goal in one sentence.
2. List each file to change or add, and what changes in it.
3. List what could break for someone with existing servers.
4. Write how to check that the change works.
5. List what is left out.

## Check
- Does every file named in the plan exist, or is it marked as new?
- Can each check be answered with yes or no?
- Does the plan cover everything in the request?

## Write
output/plan.md
