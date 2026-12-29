// Loaded only for a Cubism model. PuppetLoom previews have no external dependencies.
function script(src, integrity) {
  return new Promise((resolve, reject) => {
    const tag = document.createElement("script");
    tag.src = src;
    if (integrity) {
      tag.integrity = integrity;
      tag.crossOrigin = "anonymous";
    }
    tag.onload = resolve;
    tag.onerror = () => reject(new Error("无法载入 " + src));
    document.head.append(tag);
  });
}

let runtime;
async function loadRuntime() {
  await Promise.all([
    script("./vendor/pixi.min.js"),
    script("https://cubism.live2d.com/sdk-web/cubismcore/live2dcubismcore.min.js",
      "sha384-MeKqhuhBpq1ZqqshjOzqDOQJ/00BuDVdnNeYgPKul9hmgROzmT17WkmUeFJ9Jlrb"),
  ]);
  await script("./vendor/cubism4.min.js");
  PIXI.live2d.config.sound = false;
}

async function idle(model) {
  const { motionManager, coreModel } = model.internalModel;
  const groups = motionManager.definitions;
  // PuppetLoom exports independent autoplay tracks and also lists them as Idle alternatives.
  const tracks = Object.keys(groups).filter(name => /^autoplay/i.test(name) && groups[name].length);
  if (tracks.length) {
    const queues = await Promise.all(tracks.map(async name => {
      const motion = await motionManager.loadMotion(name, 0);
      if (!motion) throw new Error("无法读取动作 " + name);
      motion.setIsLoop(true);
      motion.setIsLoopFadeIn(false);
      const queue = new PIXI.live2d.CubismMotionQueueManager();
      queue.setEventCallback((_, event) => motionManager.emit("motion:" + event));
      queue.startMotion(motion, false, 0);
      return queue;
    }));
    delete groups.Idle;
    model.internalModel.on("afterMotionUpdate", () => {
      for (const queue of queues) queue.doUpdateMotion(coreModel, model.elapsedTime / 1000);
    });
    model.once("destroy", () => queues.forEach(queue => queue.release()));
    return;
  }
  if (groups.Idle?.length) {
    if (!await model.motion("Idle")) throw new Error("无法读取模型的 Idle 动作");
    return;
  }
  const response = await fetch("./live2d/idle.motion3.json");
  if (!response.ok) throw new Error("无法读取待机动作");
  const data = await response.json();
  const ids = coreModel.getModel().parameters.ids;
  if (!data.Curves.some(curve => ids.includes(curve.Id))) return;
  // Use the same authored motion as the desktop viewer. Avoid adding Pixi's second breath.
  model.internalModel.breath = undefined;
  const definition = { File: response.url };
  const motion = motionManager.createMotion(data, "Idle", definition);
  motion.setIsLoop(true);
  motion.setIsLoopFadeIn(false);
  groups.Idle = [definition];
  motionManager.motionGroups.Idle = [motion];
  await model.motion("Idle", 0);
}

// The same four motion groups are present in the local exports and in the site packs.
const characters = [
  { mesh: "ArtMeshLanceTip", id: "anna", label: "安娜", actions: ["点头", "眨眼", "迎风"] },
  { mesh: "ArtMeshTailTip", id: "luxier", label: "露希尔", actions: ["招手", "眨眼", "摇尾"] },
  { mesh: "ArtMeshWingL", id: "chaos", label: "卡俄斯 · 众生巡礼", actions: ["行礼", "眨眼", "展翼"] },
];
const characterGroups = ["Idle", "Greeting", "Wink", "Sway"];

async function characterMotions(model, onFinish) {
  const internal = model.internalModel;
  // The authored curves already drive both the eyelids and breathing.
  internal.eyeBlink = internal.breath = undefined;
  const manager = internal.motionManager;
  await Promise.all(characterGroups.map(async name => {
    const motion = await manager.loadMotion(name, 0);
    if (!motion) throw new Error("无法读取动作 " + name);
    motion.setIsLoop(name === "Idle");
    motion.setIsLoopFadeIn(false);
    motion.setFadeInTime(.15);
    motion.setFadeOutTime(0);
  }));
  // The manager requests Idle again when a non-looping motion finishes.
  manager.on("motionFinish", onFinish);
  await model.motion("Idle", 0, PIXI.live2d.MotionPriority.IDLE);
  return name => model.motion(name, 0, PIXI.live2d.MotionPriority.FORCE);
}

async function modelSettings(entry, files, urls) {
  if (!files.has(entry)) {
    const json = await PIXI.live2d.Live2DLoader.load({ url: entry, type: "json" });
    return new PIXI.live2d.Cubism4ModelSettings({ ...json, url: entry });
  }
  // Resolve Chinese paths and spaces as actual file names, never as remote URLs.
  const path = name => name.replaceAll("\\", "/").split("/").map(encodeURIComponent).join("/");
  const url = new URL("/" + path(entry), location.origin).href;
  const json = JSON.parse(await files.get(entry).text());
  const settings = new PIXI.live2d.Cubism4ModelSettings({ ...json, url });
  settings.resolveURL = name => {
    const resolved = new URL(path(name), url);
    const key = decodeURIComponent(resolved.pathname.slice(1));
    if (!files.has(key)) throw new Error("模型缺少文件 " + name);
    if (!urls.has(key)) urls.set(key, URL.createObjectURL(files.get(key)));
    return urls.get(key);
  };
  return settings;
}

// Pixi caches each texture by URL, including while its image is still loading.
const textureUsers = new Map();
export async function createCubismPlayer(canvas, entry, files, onFinish) {
  runtime ??= loadRuntime().catch(error => {
    runtime = undefined;
    throw error;
  });
  await runtime;
  const urls = new Map();
  const textureUrls = [];
  let model;
  let app;
  function dispose() {
    // Drop this renderer's GPU handles even if another preview still uses the image.
    if (app) {
      for (const texture of model.textures) app.renderer.texture.destroyTexture(texture.baseTexture);
    }
    model?.destroy();
    app?.destroy(false);
    for (const url of textureUrls) {
      const users = textureUsers.get(url) - 1;
      if (users) textureUsers.set(url, users);
      else {
        textureUsers.delete(url);
        PIXI.Texture.removeFromCache(url)?.destroy(true);
      }
    }
    urls.forEach(url => URL.revokeObjectURL(url));
  }
  try {
    const settings = await modelSettings(entry, files, urls);
    for (const name of settings.textures) {
      const url = settings.resolveURL(name);
      textureUrls.push(url);
      textureUsers.set(url, textureUsers.has(url) ? textureUsers.get(url) + 1 : 1);
    }
    // The bundled loader only awaits its texture promises after the moc finishes.
    await Promise.all(textureUrls.map(url => PIXI.Texture.fromURL(url)));
    model = await PIXI.live2d.Live2DModel.from(settings, {
      autoUpdate: false, autoInteract: false, motionPreload: "NONE",
    });
    const { coreModel, motionManager } = model.internalModel;
    const character = characterGroups.every(group => motionManager.definitions[group]?.length)
      && characters.find(role => coreModel.getDrawableIds().includes(role.mesh));
    // As in the desktop renderer, older PuppetLoom exports have zero for every draw order.
    const orders = model.internalModel.coreModel.getDrawableRenderOrders();
    if (orders.length > 1 && orders.every(order => order === 0)) {
      orders.forEach((_, i) => { orders[i] = i; });
    }
    let playMotion;
    if (character) {
      playMotion = await characterMotions(model, onFinish);
      canvas.classList.add("has-motions", character.id);
    } else {
      await idle(model);
    }
    model.anchor.set(0.5);
    model.position.set(320, 480);
    model.scale.set(Math.min(640 / model.width, 960 / model.height));
    function mount() {
      app = new PIXI.Application({
        view: canvas, width: 640, height: 960, backgroundAlpha: 0,
        resolution: character ? 1.5 : 1,
        autoStart: false, powerPreference: "low-power",
      });
      app.stage.addChild(model);
      app.ticker.maxFPS = 30;
      app.ticker.add(() => model.update(app.ticker.deltaMS));
      model.update(1);
      app.render();
    }
    return { canvas, character, playMotion, mount, play: () => app.start(), pause: () => app.stop(), dispose };
  } catch (error) {
    dispose();
    throw error;
  }
}
