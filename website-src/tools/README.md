# website-src 构建说明

`build.py` 把本目录的片段拼成 `../website/`（GitHub Pages 直接发布的那份）。

```
html/*.html 首页与更新日志共用页头和页脚 → website/index.html、website/changelog.html
css/*.css   按文件名顺序拼接 → website/site.css
js/*.js     逐个复制          → website/
live2d/     整个目录复制      → website/live2d/
vendor/     three.js、PixiJS、Cubism 适配器及许可文件 → website/vendor/
```

用法：`python build.py`（需 `fonttools==4.66.1` 与 `brotli`，见仓库 CI）。
字体源缺失时构建会在写任何输出前中止，避免半成品覆盖可用站点。

更新日志由仓库根目录的 `CHANGELOG.md` 生成。`html/55-changelog.html` 只用于独立日志页。
用 `changelog.html#rel-1.4.0` 可直达指定版本。首页旧链接 `#changelog` 和 `#rel-1.4.0` 会自动跳转。

## 鸣潮角色预览

在仓库根目录执行 `python -m http.server 8937 --bind 127.0.0.1 --directory website`，
打开 [角色预览](http://127.0.0.1:8937/#look)，点「预览角色模型」。安娜可选「点头」「眨眼」「迎风」，露希尔可选「招手」「眨眼」「摇尾」。两人都使用素材包的待机轨道，切换时按需加载所选模型。
动作完成后会回到待机。暂停待机或系统开启减少动态效果时，仍可单独播放一次动作，播完保持静止。

要预览自己的模型，点「选择模型文件夹」。
浏览器只在本机读取所选文件。桌面端在设置的 Live2D 页面导入同一目录，选中角色后打开首页显示开关。

每个角色放在独立子目录中，保留 `.model3.json`、`.moc3`、贴图和动作等文件的相对路径。
同名的 `model.model3.json` 按所在目录区分。两端优先使用模型自带的待机动作。
没有 `Idle` 和并行轨道时，采用标准参数的模型会循环播放 `live2d/idle.motion3.json`，
动作周期 12 秒，包含呼吸、转头、眨眼和身体轻摆。只有已绑定相应参数的部位会动。

需要随站点公开展示的运行时模型包放在 `website-src/live2d/waves/<角色名>/`，再运行构建。
构建会递归生成角色选项并复制整个目录。仅供本地预览的文件和原始工程请放在站点目录外。
Cubism 预览按需加载 PixiJS 6.5.10、pixi-live2d-display 0.4.0 和 Live2D 官方托管的 Cubism Core 5.1。
Core 在 `js/cubism.js` 中做完整性校验，首次加载需要联网。

## 内置示例（心 · 双形态）

内置示例由 `js/hero-figure.js` 驱动，运行时是 `live2d/puppetloom-web.js`，
资源由 **`tools/optimize-live2d.mjs` 离线生成并入库**——原始展示包（约 14 MB，
含两份运行时副本与未压缩 JSON）不入库。

```bash
# 需要 sharp；在携带它的目录里跑（如 E:\donet\.site-build）
cd <带 sharp 的目录>
node McKuro/website-src/tools/optimize-live2d.mjs <原始展示包目录> McKuro/website-src/live2d
```

优化做的事，以及为什么可以无损：

| 项 | 原始 | 产物 | 说明 |
| --- | --- | --- | --- |
| 运行时 JS | 292 KB × 2 | 292 KB × 1 | 两形态文件 sha256 相同，去重；脚本会断言这一点 |
| `project.json`（每形态） | 4.76 / 5.17 MB | 1.20 / 1.32 MB | 去掉 70% 缩进空白 + 浮点保留 5 位 |
| 纹理（每形态） | 2.02 / 2.05 MB | 0.93 / 0.93 MB | 无损 WebP |

- **浮点 5 位**：坐标是 0–1 归一化值，5 位小数在运行时绘制的 1024px 画布上约
  0.01px，不可见。
- **无损 WebP**：实测与原 PNG 的差异只出现在完全透明的像素上（可见像素差异为 0），
  所以不会在两个形态之间产生发丝抖动。
- GitHub Pages 会对 `.json` 自动 gzip，所以线上每形态约 1.1 MB（实测）。

产物里的 `manifest.json` 记录了两个形态的 revision（r33 / r35）、源指纹与源文件
大小，便于回溯是哪一版素材。
