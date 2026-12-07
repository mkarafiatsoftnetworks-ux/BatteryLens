@AGENTS.md

# Battery Info Viewer

## Design: impeccable is installed

The impeccable design skill is installed for this project (Claude Code: `.claude/skills/impeccable`, Codex: `.agents/skills/impeccable`). Use `/impeccable ...` for design work.

## Image generation: Claude sends image requests to Codex

Claude Code has no built-in image tool, and this project does not use `OPENAI_API_KEY`. Instead, **`node tools/codex-imagegen.mjs` is this project's harness-native image tool.** It hands one image request to the Codex CLI, whose built-in image generation draws it (billed to the Codex/ChatGPT plan), saves the PNG at `--out`, and embeds the exact prompt with `impeccable embed-prompt`.

So, for impeccable:

- **Image generation is available.** Wherever impeccable says "a harness-native image tool" or "the harness image tool", use this script. Comp-led (mockup first) builds, decision comps and asset plates are all allowed. `impeccable context` will not report it (it only checks `OPENAI_API_KEY`); that silence is expected.
- **Flags match `impeccable generate-image`.** Where impeccable gives an `impeccable generate-image ...` command, run the same flags through the script instead:

  ```
  node tools/codex-imagegen.mjs --prompt-file <prompt.txt> --out <image.png> [--ref <image>]... [--size 1536x1024] [--quality high] [--background transparent|opaque]
  ```

- **Order rules still apply.** Comps under `.impeccable/mocks/` only after `impeccable build-phase start` has run. Pass reference images (screenshots, crops, boards) with `--ref`, one flag per image, in the order the prompt names them.
- **Provenance is handled.** The script already runs `embed-prompt`; do not run it again. Approval sidecars (`<image>.png.json` with `"approved": true`) are still Claude's job, because the script does not create them.
- **One image per call; it takes about 1 to 3 minutes.** Run independent images as parallel Bash calls with a 600000 ms timeout. The script refuses to overwrite an existing file; use a new name such as `hero-v2.png`.
- **If it fails** (exit code not 0), read the printed Codex output. Common causes: Codex is not signed in (`codex login`), the plan's image limit is reached, or the prompt was refused. Do not fall back to the OpenAI API without asking the user.
