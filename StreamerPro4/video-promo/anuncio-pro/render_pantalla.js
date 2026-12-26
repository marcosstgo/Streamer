// Saca pantalla.html cuadro a cuadro (30 fps) a assets/juego/<seq>/NNNN.jpg. Uso: node render_pantalla.js [seq=cuadros ...]
const PW = process.env.PLAYWRIGHT || '/home/corillo-adm/.npm/_npx/705bc6b22212b352/node_modules/playwright';
const { chromium } = require(PW); const fs = require('fs'), path = require('path');
const SEQS = process.argv[2] ? Object.fromEntries(process.argv.slice(2).map(a=>a.split("=")).map(([k,v])=>[k,+v])) : { s1: 165, s3: 170, s4: 170, s5: 130 };
(async () => {
  const b = await chromium.launch(); const g = await b.newPage({ viewport: { width: 1600, height: 900 } });
  for (const [seq, n] of Object.entries(SEQS)) {
    const out = path.join(__dirname, 'assets/juego', seq); fs.rmSync(out, { recursive: true, force: true }); fs.mkdirSync(out, { recursive: true });
    await g.goto('file://' + path.join(__dirname, 'pantalla.html') + '?seq=' + seq, { waitUntil: 'load' }); await g.evaluate(() => document.fonts.ready);
    for (let i = 0; i < n; i++) { await g.evaluate(t => seek(t), i / 30); await g.screenshot({ path: path.join(out, String(i + 1).padStart(4, '0') + '.jpg'), type: 'jpeg', quality: 92 }); }
    console.log(seq, n);
  }
  await b.close();
})();
