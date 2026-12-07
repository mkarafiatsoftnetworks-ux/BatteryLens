#!/usr/bin/env node
// codex-imagegen: Claude Code's image-generation tool for this project.
//
// Claude Code has no built-in image generator. This script hands one image
// request to the Codex CLI (`codex exec`), whose built-in image tool
// (gpt-image, counted against the Codex/ChatGPT plan, no OPENAI_API_KEY
// needed) draws it, then saves the PNG at --out and embeds the prompt into
// the file with `impeccable embed-prompt` so impeccable's provenance rules hold.
//
// The flags mirror `impeccable generate-image`, so impeccable's instructions
// map one to one:
//
//   node tools/codex-imagegen.mjs --prompt-file <prompt.txt> --out <image.png>
//        [--ref <image>]... [--size 1536x1024] [--quality high]
//        [--background transparent|opaque] [--timeout-min 15] [--no-embed]
//
// Exit code 0 means the image exists at --out. Anything else prints why.

import { spawn, spawnSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";

const projectRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");

function fail(msg, code = 1) {
  console.error(`codex-imagegen: ${msg}`);
  process.exit(code);
}

function parseArgs(argv) {
  const o = { refs: [], embed: true, timeoutMin: 15 };
  for (let i = 0; i < argv.length; i++) {
    const a = argv[i];
    const [flag, inline] = a.includes("=") ? [a.slice(0, a.indexOf("=")), a.slice(a.indexOf("=") + 1)] : [a, undefined];
    const val = () => (inline !== undefined ? inline : argv[++i]);
    switch (flag) {
      case "--prompt": o.prompt = val(); break;
      case "--prompt-file": o.promptFile = val(); break;
      case "--out": o.out = val(); break;
      case "--ref": o.refs.push(val()); break;
      case "--size": o.size = val(); break;
      case "--quality": o.quality = val(); break;
      case "--background": o.background = val(); break;
      case "--timeout-min": o.timeoutMin = Number(val()); break;
      case "--no-embed": o.embed = false; break;
      case "-h": case "--help": o.help = true; break;
      default: fail(`unknown option ${a}`, 2);
    }
  }
  return o;
}

const opts = parseArgs(process.argv.slice(2));
if (opts.help) {
  console.log(fs.readFileSync(fileURLToPath(import.meta.url), "utf8").split("\n").slice(1, 18).map(l => l.replace(/^\/\/ ?/, "")).join("\n"));
  process.exit(0);
}

let prompt = opts.prompt;
if (opts.promptFile) prompt = fs.readFileSync(path.resolve(opts.promptFile), "utf8");
if (!prompt || !prompt.trim()) fail("give the image prompt with --prompt or --prompt-file", 2);
if (!opts.out) fail("give the output path with --out (a .png path)", 2);

const outAbs = path.resolve(opts.out);
const outDir = path.dirname(outAbs);
fs.mkdirSync(outDir, { recursive: true });
if (fs.existsSync(outAbs)) fail(`${opts.out} already exists; pick a new name (for example a -v2 suffix) or delete it first`, 2);

const refsAbs = opts.refs.map(r => {
  const p = path.resolve(r);
  if (!fs.existsSync(p)) fail(`reference image not found: ${r}`, 2);
  return p;
});

// --- Locate the Codex CLI entry point (spawning codex.cmd needs a shell on Windows; codex.js does not).
function findCodexJs() {
  const candidates = [];
  if (process.env.CODEX_JS) candidates.push(process.env.CODEX_JS);
  if (process.platform === "win32" && process.env.APPDATA)
    candidates.push(path.join(process.env.APPDATA, "npm", "node_modules", "@openai", "codex", "bin", "codex.js"));
  for (const dir of (process.env.PATH || "").split(path.delimiter)) {
    candidates.push(path.join(dir, "node_modules", "@openai", "codex", "bin", "codex.js"));
    candidates.push(path.join(dir, "..", "lib", "node_modules", "@openai", "codex", "bin", "codex.js"));
  }
  return candidates.find(c => c && fs.existsSync(c));
}
const codexJs = findCodexJs();

// --- Build the instruction Codex receives.
const refLines = refsAbs.length
  ? `${refsAbs.length} reference image(s) are attached, in this order: ${refsAbs.map((r, i) => `image ${i + 1} = ${path.basename(r)}`).join(", ")}. Pass them to the image tool as input images and follow the prompt about what each contributes.`
  : "No reference images are attached.";
const specLines = [
  opts.size && `Output size: ${opts.size} pixels (use the closest size the image tool supports, same aspect ratio).`,
  opts.quality && `Quality: ${opts.quality}.`,
  opts.background === "transparent" && "Background: transparent. Request a PNG with a real alpha channel, not a painted checkerboard.",
  opts.background === "opaque" && "Background: opaque, full frame.",
].filter(Boolean).join("\n");

const startedAt = Date.now();
const instruction = `$imagegen
You are acting only as an image-generation service for another agent. Do exactly this and nothing else:

1. Generate ONE image with your built-in image generation tool (image_gen). Do not use the OpenAI API, OPENAI_API_KEY, Python, or any script to generate it. Do not run the impeccable skill or any design workflow; do not edit, create or delete any other file in this project.
2. ${refLines}
3. Save the finished image as a PNG at exactly this path, creating nothing else:
   ${outAbs}
   (Copy it there from where the image tool saved it, for example $CODEX_HOME/generated_images/.)
4. Reply with one line: SAVED <path>, or FAILED <reason>.

${specLines}

The image prompt, verbatim, between the markers. Use it as the image tool's prompt without rewriting it:
<<<PROMPT
${prompt.trim()}
PROMPT>>>`;

// --- Run codex exec, prompt on stdin (avoids shell quoting and -i swallowing the prompt).
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "codex-imagegen-"));
const lastMsgFile = path.join(tmp, "last-message.txt");
const args = [
  "exec",
  "--skip-git-repo-check",
  "--ephemeral",
  "--sandbox", "workspace-write",
  "--cd", projectRoot,
  "--color", "never",
  "-o", lastMsgFile,
];
if (!outDir.startsWith(projectRoot)) args.push("--add-dir", outDir);
for (const r of refsAbs) args.push("--image", r);
args.push("-"); // read the instruction from stdin

const cmd = codexJs ? process.execPath : "codex";
const cmdArgs = codexJs ? [codexJs, ...args] : args;
console.error(`codex-imagegen: asking Codex for an image -> ${path.relative(projectRoot, outAbs) || outAbs}`);

const child = spawn(cmd, cmdArgs, {
  cwd: projectRoot,
  stdio: ["pipe", "pipe", "pipe"],
  shell: !codexJs && process.platform === "win32",
  windowsHide: true,
});
let log = "";
child.stdout.on("data", d => { log += d; });
child.stderr.on("data", d => { log += d; });
child.stdin.end(instruction);

const timer = setTimeout(() => {
  child.kill();
  fail(`Codex did not finish within ${opts.timeoutMin} minutes`, 4);
}, opts.timeoutMin * 60_000);

child.on("error", err => { clearTimeout(timer); fail(`could not start Codex CLI (${err.message}). Is it installed and signed in? Try: codex login`, 3); });

child.on("close", code => {
  clearTimeout(timer);
  const lastMsg = fs.existsSync(lastMsgFile) ? fs.readFileSync(lastMsgFile, "utf8").trim() : "";

  // Fallback: Codex generated the image but did not copy it. Take the newest
  // PNG it wrote under $CODEX_HOME/generated_images since this run started.
  if (!fs.existsSync(outAbs)) {
    const codexHome = process.env.CODEX_HOME || path.join(os.homedir(), ".codex");
    const newest = newestImageSince(path.join(codexHome, "generated_images"), startedAt);
    if (newest) {
      fs.copyFileSync(newest, outAbs);
      console.error(`codex-imagegen: Codex left the image at ${newest}; copied it to --out`);
    }
  }

  if (!fs.existsSync(outAbs)) {
    const tail = log.split(/\r?\n/).filter(Boolean).slice(-25).join("\n");
    fail(`no image was produced (codex exit ${code}).\nCodex said: ${lastMsg || "(nothing)"}\n--- last Codex output ---\n${tail}`, 5);
  }

  const sig = fs.readFileSync(outAbs).subarray(0, 8).toString("hex");
  if (sig !== "89504e470d0a1a0a") console.error("codex-imagegen: warning: the saved file is not a PNG; convert it before shipping");

  if (opts.embed) embedPrompt(prompt.trim());
  fs.rmSync(tmp, { recursive: true, force: true });
  console.log(`SAVED ${outAbs}`);
});

function newestImageSince(dir, since) {
  let best = null, bestTime = since - 2000;
  const walk = d => {
    let entries = [];
    try { entries = fs.readdirSync(d, { withFileTypes: true }); } catch { return; }
    for (const e of entries) {
      const p = path.join(d, e.name);
      if (e.isDirectory()) walk(p);
      else if (/\.(png|webp|jpe?g)$/i.test(e.name)) {
        const t = fs.statSync(p).mtimeMs;
        if (t > bestTime) { best = p; bestTime = t; }
      }
    }
  };
  walk(dir);
  return best;
}

// Write the exact prompt into the image, as impeccable's provenance rule requires.
function embedPrompt(text) {
  const engine = path.join(projectRoot, ".claude", "skills", "impeccable", "scripts", process.platform === "win32" ? "impeccable.cmd" : "impeccable");
  if (!fs.existsSync(engine)) return console.error("codex-imagegen: impeccable engine not found; prompt not embedded");
  const promptFile = path.join(tmp, "prompt.txt");
  fs.writeFileSync(promptFile, text);
  // Spawning a .cmd needs a shell on Windows, so the whole line is pre-quoted.
  const quote = s => `"${s.replace(/"/g, '\\"')}"`;
  const line = [engine, "embed-prompt", outAbs, "--prompt-file", promptFile].map(quote).join(" ");
  const r = spawnSync(line, { shell: true, cwd: projectRoot, windowsHide: true });
  if (r.status !== 0) console.error(`codex-imagegen: embed-prompt failed: ${(r.stderr || r.stdout || "").toString().trim()}`);
  else console.error("codex-imagegen: prompt embedded in the image (impeccable provenance)");
}
