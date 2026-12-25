// Renderiza anuncio.html cuadro a cuadro (Chromium headless) → video mudo.
// node render.js fotos 1,5,9 [v]   |   node render.js video salida.mp4 [v]
const PW = process.env.PLAYWRIGHT || '/home/corillo-adm/.npm/_npx/705bc6b22212b352/node_modules/playwright';
const { chromium } = require(PW); const fs = require('fs'), path = require('path'), { spawn } = require('child_process');
const DIR = __dirname, FPS = 30, FIN = 31.0;
(async () => {
  const [modo, arg, v] = process.argv.slice(2); const vert = v === 'v';
  const W = vert ? 1080 : 1920, H = vert ? 1920 : 1080;
  const huecos = JSON.parse(fs.readFileSync(path.join(DIR, 'assets/app/huecos.json')));
  const cams = {}; for (const d of ['camara', 'c1', 'c5']) cams[d] = fs.existsSync(path.join(DIR, 'assets', d)) ? fs.readdirSync(path.join(DIR, 'assets', d)).filter(f => f.endsWith('.jpg')).length : 0;
  const camN = cams.camara;
  const juego = {}; for (const d of fs.readdirSync(path.join(DIR, 'assets/juego'))) juego[d] = fs.readdirSync(path.join(DIR, 'assets/juego', d)).length;
  const b = await chromium.launch(); const g = await b.newPage({ viewport: { width: W, height: H } });
  g.on('pageerror', e => console.error('error en la página:', e.message));
  await g.goto('file://' + path.join(DIR, 'anuncio.html') + (vert ? '?v=1' : ''), { waitUntil: 'load' });
  await g.evaluate(() => document.fonts.ready);
  await g.evaluate(([h, c, j]) => prep(h, c, j), [huecos, cams, juego]);
  console.log(`cámara: ${camN ? JSON.stringify(cams) : 'marcador (falta el clip)'}`);
  if (modo === 'zonas') {
    // Revisa cada 3 cuadros que todo texto, logo y botón quede dentro de la zona segura; con «guias» saca fotos con la zona.
    const n = Math.round(FIN * FPS), malos = {};
    for (let i = 0; i < n; i += 3) {
      await g.evaluate(x => seek(x), i / FPS);
      for (const m of await g.evaluate(() => revisarZonas())) { const k = m.que + ' → ' + m.fuera.replace(/\d+/g, ''); (malos[k] ||= []).push(+(i / FPS).toFixed(1) + 's(' + m.fuera + ')'); }
    }
    const ks = Object.keys(malos);
    console.log(ks.length ? `FUERA DE ZONA (${vert ? 'vertical' : 'horizontal'}):\n` + ks.map(k => '  ' + k + '  ' + malos[k].slice(0, 3).join(' ') + (malos[k].length > 3 ? ` … (${malos[k].length})` : '')).join('\n') : `zona segura OK (${vert ? 'vertical' : 'horizontal'})`);
    if (arg) { fs.mkdirSync(path.join(DIR, 'salida/guias'), { recursive: true }); await g.evaluate(() => guias(true));
      for (const t of arg.split(',')) { await g.evaluate(x => seek(x), +t); await g.screenshot({ path: path.join(DIR, `salida/guias/${vert ? 'v' : 'h'}-${t}.jpg`), type: 'jpeg', quality: 85 }); } }
    await b.close(); process.exit(ks.length ? 1 : 0);
  }
  if (modo === 'fotos') {
    fs.mkdirSync(path.join(DIR, 'salida/fotos'), { recursive: true });
    for (const t of arg.split(',')) { await g.evaluate(x => seek(x), +t); await g.screenshot({ path: path.join(DIR, `salida/fotos/${vert ? 'v' : 'h'}-t${t}.jpg`), type: 'jpeg', quality: 85 }); }
  } else {
    const n = Math.round(FIN * FPS);
    const ff = spawn('ffmpeg', ['-v', 'error', '-y', '-f', 'image2pipe', '-framerate', String(FPS), '-c:v', 'png', '-i', '-', '-c:v', 'libx264', '-crf', '14', '-preset', 'slow', '-tune', 'animation', '-pix_fmt', 'yuv420p', arg], { stdio: ['pipe', 'inherit', 'inherit'] });
    for (let i = 0; i < n; i++) {
      await g.evaluate(x => seek(x), i / FPS);
      const j = await g.screenshot({ type: 'png' });  // PNG: sin pérdida, letras nítidas
      if (!ff.stdin.write(j)) await new Promise(r => ff.stdin.once('drain', r));
      if (i % 150 === 0) console.log(i, '/', n);
    }
    ff.stdin.end(); await new Promise(r => ff.on('close', r));
  }
  await b.close();
})();
