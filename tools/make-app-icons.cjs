// 用法：安装开发工具 sharp 和 ico-endec 后运行 node tools/make-app-icons.cjs。
// 只在更换 SVG 时运行，构建和打包使用已导出的图标。
const fs = require('node:fs');
const path = require('node:path');
const sharp = require('sharp');
const ico = require('ico-endec');

const assets = path.resolve(__dirname, '../src/McKuro/Assets');
const svg = fs.readFileSync(path.join(assets, 'TacetWing-Auto.svg'), 'utf8');
// SVG 的系统深色媒体查询不会在桌面位图中触发，导出时显式应用。
const dark = svg.replace(/@media[^{}]+\{([\s\S]+)\}\s*<\/style>/, '$1</style>');

function render(source, size, desktop = false) {
    // 系统图标无法随应用主题换色，固定衬底；小尺寸加粗细线，保留翼刃之间的负空间。
    const plate = '<rect x="14" y="14" width="484" height="484" rx="112" fill="#101B31" stroke="#58657E" stroke-width="5"/>';
    const scale = desktop ? (size <= 24 ? 0.55 : 0.52) : 0.60;
    const weight = size <= 24 ? 15 : size <= 40 || !desktop ? 7 : 0;
    const icon = source.replace('<g transform=', (desktop ? plate : '') + '<g transform=')
        .replace('scale(0.57)', `scale(${scale})`)
        .replaceAll(/fill="url\(#tw-adapt-(wave|wing)\)"/g, (fill, part) =>
            `${fill} stroke="url(#tw-adapt-${part})" stroke-linejoin="round" stroke-width="${part === 'wave' ? weight : weight / 2}"`);
    return sharp(Buffer.from(icon), { density: 144 }).resize(size, size).png().toBuffer();
}

async function main() {
    const sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
    const frames = await Promise.all(sizes.map(size => render(dark, size, true)));
    const icon = ico.encode(frames);
    // ico-endec 写入的是 PNG 每通道位数，ICO 目录记录的是每像素位数。
    sizes.forEach((_, i) => icon.writeUInt16LE(32, 6 + 16 * i + 6));
    fs.writeFileSync(path.join(assets, 'app.ico'), icon);
    fs.writeFileSync(path.join(assets, 'app-256.png'), frames.at(-1));
    fs.writeFileSync(path.join(assets, 'app-1024.png'), await render(dark, 1024, true));
    fs.writeFileSync(path.join(assets, 'tacet-light.png'), await render(svg, 128));
    fs.writeFileSync(path.join(assets, 'tacet-dark.png'), await render(dark, 128));

    const android = path.resolve(__dirname, '../mobile/android/app/src/main/res');
    fs.writeFileSync(path.resolve(__dirname, '../mobile/assets/app-256.png'), frames.at(-1));
    for (const [density, size] of Object.entries({mdpi: 48, hdpi: 72, xhdpi: 96, xxhdpi: 144, xxxhdpi: 192})) {
        fs.writeFileSync(path.join(android, `mipmap-${density}`, 'ic_launcher.png'), await render(dark, size, true));
    }
    fs.writeFileSync(path.join(android, 'drawable-xxxhdpi', 'tacet_wing.png'), await render(dark, 256));
}

main();
