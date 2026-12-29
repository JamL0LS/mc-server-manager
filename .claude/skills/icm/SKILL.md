---
name: icm
description: Sorts a project into numbered step folders with one short contract per step, so Claude reads only the files a step needs. Use for "/icm", "set up icm", "sort this project into steps", "add a step", "run step 02", or when a job runs often in the same order.
---

# ICM: one folder per step

Based on the Interpretable Context Methodology by Jake Van Clief (MIT licence):
https://github.com/RinDig/Interpretable-Context-Methodology

The folders carry the order. Each step has one short contract that says what to read, what to do and what to write.
Read the contract and the files it names. Leave everything else closed.

## The layout
```
CONTEXT.md                 the map: which step does what (under 40 lines)
steps/
  01-research/
    CONTEXT.md             the contract of this step (under 60 lines)
    reference/             rules and examples that stay the same
    output/                what this step made
  02-script/
    ...
shared/                    files that more than one step needs
```

## Set up a project (`/icm`)
1. List the file names in the project. When a name does not tell you what the file is, read its first 15 lines only.
2. If the project is empty or the work is not clear, ask one question: "What do you make here, step by step?"
3. Propose 3 to 6 steps. One step does one job and leaves one result that a person can check. Show a table: step, what it
   reads, what it writes, which of the existing files go there.
4. STOP and wait for a yes. Do not create or move anything before that.
5. After the yes, create the folders, the map and one contract per step.
   Old results go to `output/` of the step that makes them. Good examples go to `reference/`.
6. Move files only as the table says. Never delete or rename a file. Never overwrite a file: if the name is taken, keep both.
   Leave code, build files and anything another file points to where it is, and name its path in the contract instead.
7. Add this line to the CLAUDE.md in the project (create the file if there is none):
   `Start at CONTEXT.md. Open one step, read its contract and only the files it names.`
8. Show the new folder tree. Name the first step to run and what I must give it, for example a topic.

## The contract of a step (`steps/NN-name/CONTEXT.md`)
```
# Step 02: script
Job: one sentence.

## Read
| file | which part | why |
|---|---|---|
| ../01-research/output/notes.md | all | the facts |
| reference/voice.md | "Tone" | how it sounds |
| ../../prices.csv | all | a file that stays in the project folder |

## Do
1. One concrete action per line.

## Check
- A test anyone can answer with yes or no.

## Write
output/script.md
```

## Run a step ("run step 02")
1. Read the map, then the contract of that step, then the files under "Read". Nothing else.
2. A file is missing? Say which one and stop.
3. Do the work, go through "Check", fix what fails, save the result in `output/`.
   Is there already a result with that name? Add -v2 to the new one.
4. Tell me in two lines what you made and what the next step is. Do not start the next step on your own.
   I may edit the result first. The next step uses my edited version.

## Keep it small
- Every fact has one home. If two steps need it, it goes to `shared/`.
- "Read" names a file and the part of it. Never "read the whole project".
- A contract that grows over 60 lines: move the details to `reference/` and name the section.
- A job you do once is not a step. Skip ICM for it.
