# Common measurements for Lucy's local models

One program, `Bench.exe`, measures every model, engine and setting in the same way. Lucy's own code writes the prompts and reads the replies, so a result is what a user of Lucy would get.

## How to run

GitHub Actions, because the models cannot be downloaded from the development containers. Every file in `runs/` becomes one job. On your branch, delete the runs you do not need, add yours and push: the workflow **LucyAI Bench** starts when something in `tests/bench` changes.

```json
{
  "suites": ["speed", "steps", "words"],
  "repeats": 1,
  "base": "74b7090",
  "variants": [
    { "name": "words today", "role": "words" },
    { "name": "new", "role": "words", "gguf": "https://huggingface.co/…/resolve/<commit>/x.gguf", "args": "--flash-attn on" }
  ]
}
```

| Field | Meaning |
| --- | --- |
| `role` | `steps`: a decision model on `/v1/systemone`. `words`: writing and conversation. `planner`: a language model that also chooses the steps |
| `gguf` | Model address. Without it, the model this version of Lucy installs on that machine (since 1.13 it depends on the hardware) |
| `engine` | Address of a llama.cpp Windows zip. Without it, Lucy's own |
| `args` | Added after Lucy's own server arguments |
| `serve` | Replaces all the arguments; `{gguf}`, `{port}` and `{draft}` are filled in |
| `draft` | Draft model, for speculative decoding |
| `cores` | Limits the server to that many logical cores |
| `gpu` | Tells Lucy's time budgets that a GPU is in use |
| `suites` | `speed`, `steps`, `words`, and any old file of `tests/corpus`, for example `unseen.jsonl` |
| `repeats` | How many times the `words` cases run |
| `base` | A commit: its Lucy is measured on the same machine, before this one, as «old …» |

The table is in the summary of the job. The log also has one `BENCH {json}` line for each variant and every wrong answer (`MISS`).

## Rules

1. Compare only inside one job, with today's version as one of the variants. Hosted machines differ up to three times.
2. `speed` runs twice, the second time in the opposite order (`… again`). If the two readings of one variant differ by more than the gain, there is no gain.
3. Do not write rules, prompts or examples while looking at the cases in `cases/`. For tuning use `tests/corpus`, or cases of your own. Report the first pass on `cases/` as such; after a correction made because of it, say so.
4. A difference of one or two cases is noise. Repeat, or call it equal.
5. Say what was measured here and what is a published claim.
6. Report the licence of every model. Lucy is MIT: a model must allow free redistribution and commercial use to be a default.

A second, smaller set was closed until the final 1.13.0 was measured, once: `cases/closed-*.jsonl` (SHA-256 of the archive, fixed before any tuning: `e3aaddc5e62923760d7eebe876765808b717fe2e32e7e673f8ac64fcc411b8b0`). Results in `docs/MODELS.md`. It is spent now: write a new one for the next round.

## What is reported

| | |
| --- | --- |
| `download_mb` | Model and draft |
| `ready_s` | From starting the server to its first answer, the file just downloaded or read |
| `peak_mb`, `private_mb` | Peak working set (counts the mapped model file) and peak private memory (does not) |
| `question_ms` | One decision among 41 options |
| `read_tps`, `write_tps`, `letter_s` | Tokens read and written per second, and seconds for a 160-token letter after a page of notes |
| `steps right` | Next step correct, by group: `type`, `command`, `done`, `ask` |
| `wrong presses without asking` | The error that matters most |
| `words right` | Facts kept, no invented numbers, instructions not copied, right language, by kind: `mail`, `prose`, `chat`, `sum`, `table` |

`words` is checked with patterns: it finds lost facts, not dull prose. Read the texts in the log before choosing a model.

## Lucy 1.12.0, the starting point

One hosted machine (AMD, 2 physical cores, 4 logical, 16 GB), llama.cpp b12939 on the CPU, 31 December 2026.

| | 4 logical cores | 2 logical cores |
| --- | --- | --- |
| One decision among 41 options | 4.6 s | 8.5 s |
| One step, median and 95th percentile | 5.3 s, 6.9 s | 9.4 s, 12.4 s |
| Steps right, new cases | 61 of 76 | 61 of 76 |
| Wrong presses without asking | 1 of 46 | 1 of 46 |
| Steps right, `unseen.jsonl` | 80 of 92 | 80 of 92 |
| Qwen 3.5 2B, tokens read and written per second | 117, 23 | 69, 15.5 |
| Peak working set, d3-lite and Qwen | 1.0 GB, 3.2 GB | 1.0 GB, 3.0 GB |

The first pass of `words` showed two patterns too strict and one check missing (invented numbers). With them corrected, Qwen 3.5 2B gives 65 right out of 96 (three passes of 32): mails 29 of 30, chat 15 of 24, summaries 12 of 15, tables 4 of 9, documents 5 of 18. Private memory 3.0 GB.

## Hardware tiers

Chosen from what is free on the user's PC, not from its name. The limits are a starting point, to be corrected by the measurements.

| Tier | PC | Measured here? |
| --- | --- | --- |
| T0 | CPU with 2 cores or 4–6 GB of memory | Yes, roughly: the hosted machine has 2 physical cores (4 logical) and 16 GB. `"cores": 2` leaves it one physical core, the worst case |
| T1 | CPU with 4 or more cores, 8 GB or more | Not directly: expect better speed than the hosted machine |
| T2 | Integrated GPU, or a dedicated one with 2–4 GB | No |
| T3 | Dedicated GPU with 6–8 GB | No |
| T4 | Dedicated GPU with 12 GB or more | No |

Quality does not depend on the machine: a model for T2–T4 can have its quality measured here, on the CPU. Its speed there remains a published claim until somebody tries it. Cases that run out of time on the CPU count as wrong: report `answered` next to the result.
