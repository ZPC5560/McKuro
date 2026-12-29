const host = document.getElementById("hero-figure");
const choice = document.getElementById("model-choice");
const status = document.getElementById("model-status");
const idle = document.getElementById("model-idle");
const motions = document.getElementById("model-motions");
const files = document.getElementById("model-files");
const reduced = matchMedia("(prefers-reduced-motion: reduce)");
const forms = new Map([["form1", null], ["form2", null]]);
let local = new Map();
let current;
let selected;
let activeMotion;
let visible = false;
let paused = reduced.matches;
let request = 0;

function syncPlayback() {
  const onscreen = visible && !document.hidden;
  if (onscreen && (!paused || activeMotion)) current?.play();
  else current?.pause();
  idle.textContent = paused ? "播放待机" : "暂停待机";
  host.toggleAttribute("data-playing", onscreen && !paused);
}

function setMotion(button) {
  activeMotion?.removeAttribute("aria-current");
  activeMotion = button;
  activeMotion?.setAttribute("aria-current", "true");
  current?.canvas.classList.toggle("is-close", !!button && button.dataset.motion !== "Sway");
  syncPlayback();
}

motions.addEventListener("click", async event => {
  const button = event.target.closest("button");
  const player = current;
  if (!button || !player?.playMotion) return;
  if (await player.playMotion(button.dataset.motion) && player === current) setMotion(button);
});

async function load(value, directory = local) {
  const canvas = document.createElement("canvas");
  canvas.className = "hero__l2d";
  if (forms.has(value)) {
    const { PuppetLoomWebPlayer } = await import("./live2d/puppetloom-web.js");
    const player = await PuppetLoomWebPlayer.create({
      projectUrl: "./live2d/" + value + "/project.json",
      canvas, autoplay: false, pointerLook: false,
    });
    host.append(canvas);
    player.renderer.restartMotion();
    return player;
  }
  const { createCubismPlayer } = await import("./cubism.js" + new URL(import.meta.url).search);
  return createCubismPlayer(canvas, value, directory, () => {
    if (current?.canvas === canvas) setMotion();
  });
}

function release(player) {
  if (!player || player.renderer) return;
  player.dispose();
  player.canvas.remove();
}

async function select() {
  const id = ++request;
  const option = choice.selectedOptions[0];
  const value = option.value;
  motions.inert = true;
  status.textContent = "正在载入模型…";
  status.hidden = false;
  let player;
  try {
    if (forms.has(value) && !forms.get(value)) forms.set(value, load(value));
    player = await (forms.get(value) ?? load(value));
    if (id !== request) {
      release(player);
      return;
    }
    // Cubism's shared shader must only be bound by the winning request.
    if (player.mount) {
      player.mount();
      host.append(player.canvas);
    }
    if (current && current !== player) {
      const previous = current;
      previous.pause();
      previous.canvas.classList.remove("is-on");
      setTimeout(() => release(previous), reduced.matches ? 0 : 170);
    }
    current = player;
    selected = option;
    player.canvas.classList.add("is-on");
    idle.disabled = false;
    status.hidden = true;
    if (player.character) {
      motions.setAttribute("aria-label", player.character.label + "动作");
      motions.querySelectorAll("button").forEach((button, i) => {
        button.textContent = player.character.actions[i];
      });
    }
    motions.hidden = !player.playMotion;
    motions.inert = false;
    setMotion();
  } catch (error) {
    if (player !== current) release(player);
    if (forms.has(value)) forms.set(value, null);
    if (id !== request) return;
    if (selected?.isConnected) selected.selected = true;
    else if (current) {
      release(current);
      current = undefined;
      idle.disabled = true;
    }
    motions.hidden = !current?.playMotion;
    motions.inert = false;
    status.textContent = "模型加载失败，请检查文件是否完整、网络和 WebGL 支持。";
    console.error(error);
  }
}

document.getElementById("pick-model").addEventListener("click", () => files.click());
files.addEventListener("change", () => {
  const folder = [...files.files];
  files.value = "";
  const entries = folder.filter(file => file.name.endsWith(".model3.json"))
    .sort((a, b) => a.webkitRelativePath.localeCompare(b.webkitRelativePath, "zh"));
  if (!entries.length) {
    status.hidden = false;
    status.textContent = "请选择包含 .model3.json 的文件夹。";
    return;
  }
  for (const option of [...choice.options]) if (local.has(option.value)) option.remove();
  local = new Map(folder.map(file => [file.webkitRelativePath, file]));
  for (const file of entries) {
    const path = file.webkitRelativePath;
    const fileLabel = path.slice(path.indexOf("/") + 1, -".model3.json".length).replace(/\/model$/, "");
    const label = fileLabel === "model" ? path.slice(0, path.indexOf("/")) : fileLabel;
    choice.add(new Option(label, path));
  }
  choice.value = entries[0].webkitRelativePath;
  select();
});
choice.addEventListener("change", select);
idle.addEventListener("click", () => {
  paused = !paused;
  syncPlayback();
});
new IntersectionObserver(([entry]) => {
  visible = entry.isIntersecting;
  syncPlayback();
}).observe(host);
document.addEventListener("visibilitychange", syncPlayback);
reduced.addEventListener("change", () => {
  paused = reduced.matches;
  syncPlayback();
});
window.addEventListener("pagehide", event => {
  if (event.persisted) return;
  request++;
  release(current);
  forms.forEach(async pending => (await pending)?.dispose());
});
select();
