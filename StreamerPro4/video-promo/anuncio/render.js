// Renderiza anuncio.html cuadro a cuadro (Chromium headless) → video mudo.
// node render.js fotos 1,5,9 [v]   |   node render.js video salida.mp4 [v]
const PW = process.env.PLAYWRIGHT || '/home/corillo-adm/.npm/_npx/705bc6b22212b352/node_modules/playwright';
const { chromium } = require(PW); const fs = require('fs'), path = require('path'), { spawn } = require('child_process');
const DIR = __dirname, FPS = 30, FIN = 31.0;
(async () => {
  const [modo, arg, v] = process.argv.slice(2); const vert = v === 'v';
  const W = vert ? 1080 : 1920, H = vert ? 1920 : 1080;
  const huecos = JSON.parse(fs.readFileSync(path.join(DIR, 'assets/app/huecos.json')));
  const camN = fs.existsSync(path.join(DIR, 'assets/camara')) ? fs.readdirSync(path.join(DIR, 'assets/camara')).filter(f => f.endsWith('.jpg')).length : 0;
  const juego = {}; for (const d of fs.readdirSync(path.join(DIR, 'assets/juego'))) juego[d] = fs.readdirSync(path.join(DIR, 'assets/juego', d)).length;
  const b = await chromium.launch(); const g = await b.newPage({ viewport: { width: W, height: H } });
  g.on('pageerror', e => console.error('error en la página:', e.message));
  await g.goto('file://' + path.join(DIR, 'anuncio.html') + (vert ? '?v=1' : ''), { waitUntil: 'load' });
  await g.evaluate(() => document.fonts.ready);
  await g.evaluate(([h, c, j]) => prep(h, c, j), [huecos, camN, juego]);
  console.log(`cámara: ${camN ? camN + ' cuadros' : 'marcador (falta el clip)'}`);
  if (modo === 'fotos') {
    fs.mkdirSync(path.join(DIR, 'salida/fotos'), { recursive: true });
    for (const t of arg.split(',')) { await g.evaluate(x => seek(x), +t); await g.screenshot({ path: path.join(DIR, `salida/fotos/${vert ? 'v' : 'h'}-t${t}.jpg`), type: 'jpeg', quality: 85 }); }
  } else {
    const n = Math.round(FIN * FPS);
    const ff = spawn('ffmpeg', ['-v', 'error', '-y', '-f', 'image2pipe', '-framerate', String(FPS), '-c:v', 'mjpeg', '-i', '-', '-c:v', 'libx264', '-crf', '16', '-preset', 'medium', '-pix_fmt', 'yuv420p', arg], { stdio: ['pipe', 'inherit', 'inherit'] });
    for (let i = 0; i < n; i++) {
      await g.evaluate(x => seek(x), i / FPS);
      const j = await g.screenshot({ type: 'jpeg', quality: 95 });
      if (!ff.stdin.write(j)) await new Promise(r => ff.stdin.once('drain', r));
      if (i % 150 === 0) console.log(i, '/', n);
    }
    ff.stdin.end(); await new Promise(r => ff.on('close', r));
  }
  await b.close();
})();
