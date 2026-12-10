// Mede o que cada conta está fazendo por dentro (só observa, não altera nada).
// Requer o app aberto com:  PokeIdleMulti.exe --diagnostico
// Uso:  node tools/diagnostico.mjs [segundos]   (padrão: 600 = 10 minutos)
// Mostra um resumo a cada minuto e o relatório completo no final.

const SECS = Number(process.argv[2] ?? 600);
const SAMPLE_US = SECS > 60 ? 5000 : 1000; // medições longas: amostra a cada 5 ms para não pesar
const BASE = 'http://127.0.0.1:9222';

function connect(wsUrl) {
  const ws = new WebSocket(wsUrl);
  let nextId = 0;
  const pending = new Map();
  const listeners = [];
  ws.onmessage = (ev) => {
    const m = JSON.parse(ev.data);
    if (m.id && pending.has(m.id)) {
      const { res, rej } = pending.get(m.id);
      pending.delete(m.id);
      m.error ? rej(new Error(m.error.message)) : res(m.result);
    } else listeners.forEach((l) => l(m));
  };
  const ready = new Promise((r, j) => { ws.onopen = r; ws.onerror = j; });
  const send = (method, params = {}) => new Promise((res, rej) => {
    const id = ++nextId;
    pending.set(id, { res, rej });
    ws.send(JSON.stringify({ id, method, params }));
  });
  return { ready, send, on: (f) => listeners.push(f), close: () => ws.close() };
}

const INFO_EXPR = `JSON.stringify({
  conta: window.__pmConta ?? '?',
  hidden: document.hidden,
  url: location.href.slice(0, 80),
  dom: document.getElementsByTagName('*').length,
  canvas: document.querySelectorAll('canvas').length,
  gifs: [...document.images].filter(i => /\\.gif/i.test(i.currentSrc || i.src)).length,
  imgs: document.images.length,
  media: [...document.querySelectorAll('audio,video')].map(m => ({
    tag: m.tagName, paused: m.paused, muted: m.muted, loop: m.loop, src: (m.currentSrc || '').slice(-50) })),
  cssAnims: document.getAnimations ? document.getAnimations().filter(a => a.playState === 'running').length : -1,
})`;

async function measure(target) {
  const c = connect(target.webSocketDebuggerUrl);
  await c.ready;
  const info = JSON.parse((await c.send('Runtime.evaluate', { expression: INFO_EXPR, returnByValue: true })).result.value);

  let wsIn = 0, wsOut = 0, wsBytes = 0, requests = 0, anims = 0;
  c.on((m) => {
    if (m.method === 'Network.webSocketFrameReceived') { wsIn++; wsBytes += m.params.response.payloadData.length; }
    else if (m.method === 'Network.webSocketFrameSent') wsOut++;
    else if (m.method === 'Network.requestWillBeSent') requests++;
    else if (m.method === 'Animation.animationStarted') anims++;
  });

  await c.send('Performance.enable');
  await c.send('Network.enable');
  await c.send('Animation.enable');
  await c.send('Profiler.enable');
  await c.send('Profiler.setSamplingInterval', { interval: SAMPLE_US });
  const getMetrics = async () =>
    Object.fromEntries((await c.send('Performance.getMetrics')).metrics.map((x) => [x.name, x.value]));
  const m0 = await getMetrics();
  await c.send('Profiler.start');

  // Resumo a cada minuto (para ver se o consumo varia ao longo do tempo).
  const minutes = [];
  let prev = m0, prevWs = 0;
  const step = 60;
  for (let elapsed = 0; elapsed < SECS; elapsed += step) {
    const wait = Math.min(step, SECS - elapsed);
    await new Promise((r) => setTimeout(r, wait * 1000));
    const now = await getMetrics();
    const busy = ((now.TaskDuration - prev.TaskDuration) * 1000 / wait).toFixed(0);
    const js = ((now.ScriptDuration - prev.ScriptDuration) * 1000 / wait).toFixed(0);
    const ws = ((wsIn - prevWs) / wait).toFixed(1);
    const line = `min ${String(Math.round((elapsed + wait) / 60)).padStart(2)}: ocupada ${busy.padStart(4)} ms/s (JS ${js.padStart(4)}) | WS ${ws}/s`;
    minutes.push(line);
    console.log(`[conta ${info.conta}] ${line}`);
    prev = now; prevWs = wsIn;
  }

  const { profile } = await c.send('Profiler.stop');
  const m1 = Object.fromEntries((await c.send('Performance.getMetrics')).metrics.map((x) => [x.name, x.value]));
  c.close();

  // Tempo "próprio" por função a partir das amostras do profiler.
  const self = new Map();
  profile.samples.forEach((nodeId, i) => self.set(nodeId, (self.get(nodeId) ?? 0) + (profile.timeDeltas[i] ?? 0)));
  const byFn = new Map();
  for (const node of profile.nodes) {
    const t = self.get(node.id);
    if (!t) continue;
    const f = node.callFrame;
    const file = (f.url || '').split('/').pop().split('?')[0];
    const key = `${f.functionName || '(anônima)'}  ${file}${file ? ':' + (f.lineNumber + 1) : ''}`;
    byFn.set(key, (byFn.get(key) ?? 0) + t);
  }
  const total = [...byFn.values()].reduce((a, b) => a + b, 0);
  const top = [...byFn.entries()].sort((a, b) => b[1] - a[1]).slice(0, 12)
    .map(([k, us]) => `      ${(100 * us / total).toFixed(1).padStart(5)}%  ${(us / 1000 / SECS).toFixed(1).padStart(6)} ms/s  ${k}`);

  const d = (k) => ((m1[k] ?? 0) - (m0[k] ?? 0));
  const perSec = (k, mult = 1000) => (d(k) * mult / SECS).toFixed(1);
  return [
    `\n=== Conta ${info.conta} ${info.hidden ? '(ESCONDIDA)' : '(NA TELA)'}  ${info.url}`,
    `  Thread principal ocupada: ${perSec('TaskDuration')} ms por segundo  (${(d('TaskDuration') * 100 / SECS).toFixed(1)}% de 1 núcleo)`,
    `    JavaScript: ${perSec('ScriptDuration')} ms/s | Layout: ${perSec('LayoutDuration')} ms/s (${perSec('LayoutCount', 1)}x/s) | Estilo: ${perSec('RecalcStyleDuration')} ms/s (${perSec('RecalcStyleCount', 1)}x/s)`,
    `  Mensagens do servidor (WebSocket): ${(wsIn / SECS).toFixed(1)}/s recebidas, ${(wsOut / SECS).toFixed(1)}/s enviadas, ${(wsBytes / 1024 / SECS).toFixed(1)} KB/s | requisições HTTP: ${(requests / SECS).toFixed(1)}/s`,
    `  Página: ${info.dom} elementos, ${info.canvas} canvas, ${info.imgs} imagens (${info.gifs} GIFs), ${info.cssAnims} animações CSS rodando, ${anims} animações iniciadas no período`,
    `  Áudio/vídeo: ${info.media.length ? JSON.stringify(info.media) : 'nenhum elemento <audio>/<video> (pode usar Web Audio)'}`,
    `  Minuto a minuto:`,
    ...minutes.map((l) => `      ${l}`),
    `  Funções que mais gastam:`,
    ...top,
  ].join('\n');
}

const targets = (await (await fetch(`${BASE}/json/list`)).json()).filter((t) => t.type === 'page');
console.log(`Medindo ${targets.length} páginas por ${SECS}s...`);
const results = await Promise.allSettled(targets.map(measure));
for (const r of results) console.log(r.status === 'fulfilled' ? r.value : `\n(erro: ${r.reason})`);
