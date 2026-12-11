// Rebuild the RGB24 Unity resources with Node and sharp. Coordinates below
// use Unity's bottom-left texture origin, including the flipped SVG raster.
const sharp = require("sharp");
const { writeFileSync } = require("node:fs");
const { join } = require("node:path");
const { gzipSync } = require("node:zlib");

function hash(x, y, seed) {
    let n = Math.imul(x + seed, 374761393) + Math.imul(y, 668265263);
    n = Math.imul(n ^ (n >>> 13), 1274126177);
    return ((n ^ (n >>> 16)) >>> 0) / 4294967296;
}

const mix = (a, b, t) => a + (b - a) * t;
const clamp = x => Math.max(0, Math.min(1, x));
function noise(x, y, sx, sy, width, height, seed) {
    const ix = Math.floor(x / sx), iy = Math.floor(y / sy);
    const value = (dx, dy) => hash((ix + dx) % (width / sx), (iy + dy) % (height / sy), seed);
    const smooth = t => t * t * (3 - 2 * t);
    const tx = smooth(x / sx - ix), ty = smooth(y / sy - iy);
    return mix(mix(value(0, 0), value(1, 0), tx), mix(value(0, 1), value(1, 1), tx), ty);
}

function weather(image, width, height, edgeAt) {
    const dust = [149, 129, 99], exposed = [125, 117, 101];
    for (let y = 0; y < height; y++) {
        for (let x = 0; x < width; x++) {
            const broad = noise(x, y, 64, 32, width, height, 17);
            const mottling = noise(x, y, 8, 8, width, height, 43);
            const grain = hash(x, y, 13);
            const edge = edgeAt(x, y);
            const film = 0.045 + 0.22 * broad * mottling + 0.12 * edge * mottling;
            const scuff = noise(x, y, 8, 2, width, height, 61);
            const chips = clamp((scuff + 0.17 * grain + edge * 0.19 - 1.01) * 4);
            const light = 0.91 + 0.11 * broad + 0.06 * (grain - 0.5);
            const index = 3 * (y * width + x);
            for (let c = 0; c < 3; c++) {
                const paint = mix(image[index + c], dust[c], film) * light;
                image[index + c] = Math.round(mix(paint, exposed[c], chips));
            }
        }
    }
}

function save(name, pixels) {
    writeFileSync(join(__dirname, name), gzipSync(pixels, { level: 9 }));
}

function boards() {
    const period = 128, width = 4 * period;
    const yellow = [222, 181, 50], black = [37, 35, 29], brown = [136, 74, 34], red = [192, 49, 31];
    const patterns = {
        Cut: (cut, fill) => cut ? yellow : black,
        Fill: (cut, fill) => fill ? yellow : brown,
        Shared: (cut, fill) => cut === fill ? yellow : cut ? brown : black,
        Conflict: (cut, fill) => cut === fill ? yellow : red
    };
    for (const [name, pigment] of Object.entries(patterns)) {
        const pixels = Buffer.alloc(width * period * 3);
        for (let y = 0; y < period; y++) {
            for (let x = 0; x < width; x++) {
                // Same diagonal phases as DisturbancePixel in the terrain markings.
                const cut = (x + y) % period < period / 2;
                const fill = (x + period - 1 - y) % period < period / 2;
                pixels.set(pigment(cut, fill), 3 * (y * width + x));
            }
        }
        // These are the four shared edges in FenceGeometry.AddTape.
        weather(pixels, width, period, (x, y) => {
            const distance = Math.min(y, period - y, Math.abs(y - 0.05 * period),
                Math.abs(y - 0.25 * period), Math.abs(y - 0.30 * period));
            return Math.exp(-distance / 2);
        });
        save("Board." + name + ".gz", pixels);
    }
}

async function signs() {
    const width = 512, height = 256;
    const pixels = await sharp(join(__dirname, "WarningSigns.svg"), { density: 144 })
        .resize(width, height).removeAlpha().flip().raw().toBuffer();
    weather(pixels, width, height, (x, y) => {
        // Distance to the stamped plate edges in the sign atlas.
        const dx = Math.abs((x % 256) - 128), dy = Math.abs(y - 128);
        const distance = x < 256 ? Math.min(124 - dx, 124 - dy, (176 - dx - dy) / Math.SQRT2)
            : Math.min(y - 8, (252 - y - dx * 244 / 124) / Math.hypot(1, 244 / 124));
        return Math.exp(-Math.abs(distance) / 4);
    });
    // Break up the broad red paint and the stencilled hand with windblown grit
    // and fine chips near the stamped octagon's rim.
    const grime = [103, 87, 67];
    for (let y = 0; y < height; y++) {
        for (let x = 0; x < 256; x++) {
            const dx = Math.abs(x - 128), dy = Math.abs(y - 128);
            const rim = Math.min(124 - dx, 124 - dy, (176 - dx - dy) / Math.SQRT2);
            const edge = Math.exp(-Math.abs(rim - 6) / 9);
            const grit = noise(x, y, 4, 8, 256, 256, 77);
            const dust = noise(x, y, 16, 32, 256, 256, 31);
            const fleck = clamp((grit + 0.3 * hash(x, y, 81) + 0.23 * edge - 0.99) * 2.8);
            const wear = clamp(0.06 + 0.28 * dust * grit + 0.57 * fleck);
            const index = 3 * (y * width + x);
            for (let c = 0; c < 3; c++) pixels[index + c] = Math.round(mix(pixels[index + c], grime[c], wear));
        }
    }
    save("WarningSigns.rgb.gz", pixels);
}

boards();
signs().catch(error => { console.error(error); process.exitCode = 1; });
