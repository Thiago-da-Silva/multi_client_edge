namespace PokeIdleMulti;

/// <summary>
/// Motor do sniper que roda DENTRO da página do jogo (uma cópia por conta). Cada conta tem um papel, que o app
/// decide e manda por window.__pmSniper.config(...):
///  - OBSERVADORA (só uma conta): a cada poucos segundos pede o resumo do mercado; quando um item das regras
///    aparece no teto, pede a lista de vendedores e avisa o app de cada anúncio no teto (e dos que sumirem);
///  - COMPRADORA: recebe do app os anúncios (window.__pmSniper.comprar) e compra na liberação, pelo relógio do
///    servidor, igual ao botão do jogo. Conta ao app tudo o que acontece (agendado, disparado, no sorteio,
///    comprou, perdeu, já saiu…).
/// Assim só uma conta consulta o mercado, em vez de todas. Sem papel, o motor só lê o catálogo do mercado
/// (para a janela do sniper listar os itens) e não envia nada ao servidor.
/// </summary>
static class SniperScript
{
    public const string Code = """
        (() => {
          if (window !== window.top || window.__pmSniper) return;
          const wv = window.chrome && window.chrome.webview;
          if (!wv) return;
          const post = (o) => { try { o.pmSn = 1; wv.postMessage(o); } catch (e) {} };

          // ---------- Conexão do jogo ----------
          const NativeWS = window.WebSocket;
          const nativeSend = NativeWS.prototype.send;
          let ws = null;
          function grab(sock) {
            if (!sock || sock === ws || sock.__pmSn) return;
            if (!String(sock.url || '').includes('pokeidle.io')) return;
            sock.__pmSn = true;
            ws = sock;
            sock.addEventListener('message', (ev) => {
              const d = ev.data;
              if (typeof d !== 'string' || d.charCodeAt(0) !== 123) return;
              const m = /^\{"t":"(\w+)"/.exec(d.slice(0, 24));
              const t = m ? m[1] : '';
              if (t === 'estado') {
                if (!/"(gold|orbs)":/.test(d)) {
                  // Estado sem saldo (a maioria): só acerta o relógio do servidor, sem montar o pacote todo.
                  const r = /"servidorAgora":(\d+)/.exec(d);
                  if (r) desvio = Date.now() - Number(r[1]);
                  return;
                }
              } else if (t === 'market') {
                if (!cfg.observar && d.indexOf('"aba":"itens"') < 0) return; // a lista de vendedores só interessa à observadora
              } else if (t === 'batalha') {
                if (!cfg.comprar || !/"k":"(mktSorteio|marketComprado|aviso)"/.test(d)) return;
              } else if (t === 'erro') {
                if (!cfg.comprar) return;
              } else if (t !== 'welcome') return;
              let p;
              try { p = JSON.parse(d); } catch (e) { return; }
              try { pacote(t, p); } catch (e) {}
            });
          }
          function PMWebSocket(...a) { const s = new NativeWS(...a); grab(s); return s; }
          PMWebSocket.prototype = NativeWS.prototype;
          for (const k of ['CONNECTING', 'OPEN', 'CLOSING', 'CLOSED']) PMWebSocket[k] = NativeWS[k];
          window.WebSocket = PMWebSocket;
          NativeWS.prototype.send = function (data) { grab(this); return nativeSend.apply(this, arguments); };
          const enviar = (o) => {
            if (!ws || ws.readyState !== 1) return false;
            try { nativeSend.call(ws, JSON.stringify(o)); return true; } catch (e) { return false; }
          };

          // ---------- Timers que não atrasam com a conta escondida ----------
          // Escondida, a página só roda timers ~1x por segundo (economia). Quem conta o tempo é o app.
          const tPend = new Map();
          let tSeq = 1;
          wv.addEventListener('message', (e) => {
            const d = e.data;
            if (!d || typeof d.pmSnT !== 'number') return;
            const f = tPend.get(d.pmSnT);
            if (!f) return;
            tPend.delete(d.pmSnT);
            try { f(); } catch (err) {}
          });
          const depois = (ms, fn) => {
            ms = Math.max(0, Math.round(ms));
            if (!document.hidden || ms > 600000) return void setTimeout(fn, ms);
            const id = tSeq++;
            tPend.set(id, fn);
            post({ tid: id, ms });
          };

          // ---------- Estado ----------
          const CFG0 = { observar: false, comprar: false, regras: [], varreduraMs: 3000, tag: 'ambos' };
          let cfg = Object.assign({}, CFG0);
          let regras = new Map();          // itemId -> regra
          let desvio = 0;                  // Date.now() - relógio do servidor
          const agoraSrv = () => Date.now() - desvio;
          let gold = -1, orbs = -1;
          const reservado = { gold: 0, orb: 0 };
          const ofertas = new Map();       // compradora: id do anúncio -> ordem
          const avisados = new Map();      // observadora: id do anúncio -> { itemId, moeda, preco, compravelEm }
          const pedidoItem = new Map();    // "itemId|moeda" -> { em: quando pedimos a lista, sig: o resumo daquela hora }
          let resumoEnviado = 0, varredura = null, pulso = null;

          const evento = (o, st, det) => post({ ev: {
            st, id: o.id, regra: o.regra, item: o.itemId, nome: o.nome, preco: o.preco, moeda: o.moeda,
            qtd: o.qtd, vendedor: o.vendedor || '', det: det || '',
            disputa: o.total || 0, levou: (o.levou || []).join(', ') } });

          // Quantos jogadores pediram no sorteio e quem levou: o jogo manda isso ao entrar, nas listas que
          // chegam durante o sorteio e no fim. Guarda o maior total visto (o primeiro ainda está crescendo).
          function contarDisputa(o, e) {
            const quem = Array.isArray(e.quem) ? e.quem.length : 0;
            o.total = Math.max(o.total || 0, Number(e.total) || 0, quem);
            if (e.eu) o.eu = String(e.eu);
            if (!Array.isArray(e.levaram)) return;
            for (const c of e.levaram) {
              const nick = c && c.nick ? String(c.nick) : '';
              if (!nick || nick === o.eu) continue;
              o.levou ??= [];
              if (!o.levou.includes(nick)) o.levou.push(nick);
            }
          }

          function emVoo(regraId) {
            let n = 0;
            for (const o of ofertas.values()) if (o.regra === regraId && !o.fim) n += o.qtd;
            return n;
          }

          function fechar(o, st, det, qtdFinal) {
            if (o.fim) return;
            o.fim = true;
            o.fase = 'fim';
            reservado[o.moeda] = Math.max(0, reservado[o.moeda] - o.preco * o.qtd);
            if (qtdFinal != null) o.qtd = qtdFinal;
            evento(o, st, det);
            setTimeout(() => ofertas.delete(o.id), 10 * 60000); // não compra o mesmo anúncio de novo logo em seguida
          }

          // ---------- Pacotes do servidor ----------
          // Foto de cada item, na mesma ordem em que o jogo procura: fixas do jogo, itens do servidor,
          // items-icons.json e items.json (o navegador já tem os dois no cache). Sai como caminho no site.
          const FIXOS = { 70000: '/img/itens/boss-token.png', 70070: '/img/itens/golden-potion.png',
            30: '/assets/site/assets/items/dark_gem.png', 63: '/assets/site/assets/items/goggles.png',
            47: '/assets/site/assets/items/farfetchd_stick.png', 5041: '/assets/site/assets/items/farfetchd_stick.png' };
          function caminho(icon) {
            icon = String(icon || '');
            if (!icon) return '';
            const rel = icon.startsWith('site/') ? icon : icon.startsWith('/') ? 'site' + icon : 'site/assets/items/' + icon;
            return '/assets/' + rel;
          }
          let iconesFeitos = false;
          async function completarIcones(itens) {
            const faltam = itens.filter(c => !c.icone);
            if (!faltam.length || iconesFeitos) return;
            iconesFeitos = true;
            try {
              const mapa = await (await fetch('/assets/items-icons.json')).json();
              for (const c of faltam) if (mapa && mapa[c.id]) c.icone = String(mapa[c.id]).startsWith('/') ? String(mapa[c.id]) : '/assets/' + mapa[c.id];
              if (faltam.some(c => !c.icone)) {
                const todos = await (await fetch('/assets/items.json')).json();
                const porId = new Map((todos && todos.items || []).map(i => [i.id, i]));
                for (const c of faltam) if (!c.icone && porId.get(c.id) && porId.get(c.id).icon) c.icone = caminho(porId.get(c.id).icon);
              }
              post({ pronto: 1, catalogo: itens });
            } catch (e) { iconesFeitos = false; }
          }

          function pacote(t, p) {
            const srv = p.servidorAgora || (p.estado && p.estado.servidorAgora);
            if (srv) desvio = Date.now() - Number(srv);
            const est = p.estado || (t === 'estado' ? p : null);
            if (est) {
              if (typeof est.gold === 'number') gold = est.gold;
              if (typeof est.orbs === 'number') orbs = est.orbs;
            }
            if (t === 'welcome') {
              const cat = p.mercado && Array.isArray(p.mercado.catalogo) ? p.mercado.catalogo : [];
              const nossos = {};
              for (const i of (Array.isArray(p.itensNossos) ? p.itensNossos : []))
                if (i && i.id && i.icon) nossos[i.id] = String(i.icon).startsWith('/') ? String(i.icon) : caminho(i.icon);
              const itens = cat.map(c => ({ id: Number(c.id), nome: String(c.nome || c.name || ''),
                icone: FIXOS[c.id] || nossos[c.id] || ((c.icone || c.icon) ? caminho(c.icone || c.icon) : '') })).filter(c => c.id);
              post({ pronto: 1, catalogo: itens });
              completarIcones(itens);
              return;
            }
            if (t === 'market') {
              if (p.aba === 'itens' && p.resumo) return resumo(p.resumo);
              if (p.aba === 'item' && Array.isArray(p.linhas) && cfg.observar)
                return lista(Number(p.itemId), p.moeda === 'orb' ? 'orb' : 'gold', p.linhas);
              return;
            }
            if (t === 'batalha' && Array.isArray(p.ev)) {
              for (const e of p.ev) if (e) evBatalha(e);
              return;
            }
            if (t === 'erro') erro(p);
          }

          // ---------- Observadora ----------
          function resumo(r) {
            if (Date.now() - resumoEnviado > 15000) {
              resumoEnviado = Date.now();
              const precos = {};
              for (const k in r) { const x = r[k]; if (x) precos[k] = [Number(x.minGold) || 0, Number(x.minOrb) || 0, Number(x.unidades) || 0]; }
              post({ precos });
            }
            if (!cfg.observar) return;
            for (const g of regras.values()) {
              if (g.restante === 0) continue;
              const x = r[g.itemId];
              if (!x) continue;
              // A assinatura muda quando entra ou sai anúncio; igual = a lista não mudou e não precisa pedir de novo.
              const sig = (x.anuncios || 0) + '|' + (x.unidades || 0) + '|' + (x.minGold || 0) + '|' + (x.minOrb || 0);
              if (g.tetoGold > 0 && x.minGold > 0 && x.minGold <= g.tetoGold) pedirLista(g.itemId, 'gold', sig);
              if (g.tetoGemas > 0 && x.minOrb > 0 && x.minOrb <= g.tetoGemas) pedirLista(g.itemId, 'orb', sig);
            }
          }

          function pedirLista(itemId, moeda, sig) {
            // Pede a lista de vendedores só quando o resumo do item mudou (anúncio novo ou que saiu) ou a cada 30 s
            // por garantia. Antes pedia a cada varredura enquanto houvesse anúncio no teto (o anúncio fica 2 min retido).
            const k = itemId + '|' + moeda, agora = Date.now(), u = pedidoItem.get(k);
            if (u && (agora - u.em < 2500 || (u.sig === sig && agora - u.em < 30000))) return;
            pedidoItem.set(k, { em: agora, sig });
            enviar({ t: 'market.item', itemId, moeda });
          }

          const fichaVista = new Set();
          function lista(itemId, moeda, linhas) {
            // A ficha do anúncio também traz a foto: usa quando o catálogo não tinha.
            const f = linhas.length && linhas[0] && linhas[0].ficha;
            if (f && f.icone && f.nome && !fichaVista.has(itemId)) {
              fichaVista.add(itemId);
              const ic = FIXOS[itemId] || (String(f.icone).startsWith('/') ? String(f.icone) : caminho(f.icone));
              post({ pronto: 1, catalogo: [{ id: itemId, nome: String(f.nome), icone: ic }] });
            }
            // Anúncio avisado que sumiu da lista antes de liberar: o vendedor tirou do mercado.
            const vistos = new Set(linhas.map(a => Number(a && a.id)));
            const maiorPreco = linhas.reduce((m, a) => Math.max(m, Number(a && a.preco) || 0), 0);
            for (const [id, x] of avisados)
              if (x.itemId === itemId && x.moeda === moeda && !vistos.has(id) && x.compravelEm > agoraSrv() + 300 &&
                  (linhas.length < 50 || x.preco <= maiorPreco)) {
                avisados.delete(id);
                post({ sumiu: id });
              }
            const g = regras.get(itemId);
            if (!g) return;
            const teto = moeda === 'gold' ? g.tetoGold : g.tetoGemas;
            if (!(teto > 0)) return;
            for (const a of linhas) {
              if (!a) continue;
              const id = Number(a.id);
              if (!id || avisados.has(id)) continue;
              if ((a.estado && a.estado !== 'aberto') || a.comprador) continue;
              const preco = Number(a.preco);
              if (!(preco > 0) || preco > teto) continue;
              const compravelEm = Number(a.compravelEm) || 0;
              avisados.set(id, { itemId, moeda, preco, compravelEm });
              setTimeout(() => avisados.delete(id), Math.max(0, compravelEm - agoraSrv()) + 10 * 60000);
              post({ achou: { id, regra: g.id, itemId, nome: g.nome, preco, moeda, qtd: Number(a.qtd) || 1,
                vendedor: String(a.vendedor || ''), compravelEm } });
            }
          }

          // ---------- Compradora ----------
          function comprar(a) {
            if (!cfg.comprar || !a) return;
            const id = Number(a.id);
            if (!id || ofertas.has(id)) return;
            const g = regras.get(Number(a.itemId));
            if (!g) return;
            const moeda = a.moeda === 'orb' ? 'orb' : 'gold';
            const preco = Number(a.preco);
            const teto = moeda === 'gold' ? g.tetoGold : g.tetoGemas;
            if (!(preco > 0) || !(teto > 0) || preco > teto) return;
            const resta = g.restante < 0 ? Infinity : g.restante - emVoo(g.id);
            if (resta <= 0) return;
            const o = { id, regra: g.id, itemId: g.itemId, nome: g.nome, preco, moeda, qtd: Math.min(Number(a.qtd) || 1, resta),
              vendedor: String(a.vendedor || ''), compravelEm: Number(a.compravelEm) || 0, fase: 'agendado', respostas: [] };
            ofertas.set(id, o);
            const saldo = moeda === 'gold' ? gold : orbs;
            if (saldo >= 0) {
              const pode = Math.floor(Math.max(0, saldo - reservado[moeda]) / preco);
              if (pode < 1) {
                o.fim = true; o.fase = 'fim';
                setTimeout(() => ofertas.delete(id), 60000);
                evento(o, 'SEM_SALDO', `Saldo ${Math.floor(saldo).toLocaleString('pt-BR')} ${moeda === 'gold' ? 'coins' : 'gemas'}`);
                return;
              }
              o.qtd = Math.min(o.qtd, pode);
            }
            reservado[moeda] += preco * o.qtd;
            const espera = o.compravelEm - agoraSrv();
            if (espera > 40) {
              o.agendado = true;
              evento(o, 'AGENDADO', `Libera em ${Math.ceil(espera / 1000)} s`);
              depois(espera + 60, () => disparar(o));
            } else disparar(o);
          }

          function sumiu(id) {
            const o = ofertas.get(Number(id));
            if (o && o.fase === 'agendado') fechar(o, 'RETIRADO', 'Saiu do mercado antes de liberar');
          }

          // Pedido igual ao do botão do jogo. tag 'ambos': manda com e sem o sorteioUi juntos, para comparar.
          function disparar(o) {
            if (o.fim || o.fase !== 'agendado') return;
            if (!cfg.comprar) return fechar(o, 'CANCELADO', 'Sniper desligado antes da liberação');
            const g = regras.get(o.itemId);
            if (!g) return fechar(o, 'CANCELADO', 'Regra removida ou pausada');
            if (g.restante === 0) return fechar(o, 'CANCELADO', 'Quantidade da regra já completa');
            const teto = o.moeda === 'gold' ? g.tetoGold : g.tetoGemas;
            if (!(teto > 0) || o.preco > teto) return fechar(o, 'CANCELADO', 'Teto mudou antes da liberação');
            const base = { t: 'market.comprar', id: o.id, qtd: o.qtd, preco: o.preco, moeda: o.moeda };
            const pedidos = cfg.tag === 'com' ? [Object.assign({ sorteioUi: 1 }, base)]
              : cfg.tag === 'sem' ? [base]
              : [Object.assign({}, base, { sorteioUi: 1 }), base];
            let foram = 0;
            for (const p of pedidos) if (enviar(p)) foram++;
            if (!foram) return fechar(o, 'RECUSADO', 'Jogo sem conexão');
            o.fase = 'enviado';
            o.esperadas = foram;
            o.enviadoEm = Date.now();
            const atraso = Math.round(agoraSrv() - o.compravelEm);
            const qual = pedidos.length > 1 ? 'com e sem tag' : pedidos[0].sorteioUi ? 'com tag' : 'sem tag';
            evento(o, 'DISPARADO', (o.agendado ? `${atraso} ms depois da liberação` : 'Já estava liberado') + ` · ${qual}`);
            depois(15000, () => { if (o.fase === 'enviado') concluir(o, true); });
          }

          // Resposta sem o id do anúncio (aviso/erro): vale para o pedido mais antigo ainda esperando resposta.
          function aguardando() {
            let alvo = null;
            for (const o of ofertas.values())
              if (!o.fim && o.esperadas > 0 && Date.now() - o.enviadoEm < 5000 && (!alvo || o.enviadoEm < alvo.enviadoEm)) alvo = o;
            return alvo;
          }

          function anotar(o, txt) {
            o.respostas.push(txt);
            o.esperadas = Math.max(0, o.esperadas - 1);
          }

          // Sem resultado do sorteio: fecha com o que os pedidos responderam.
          function concluir(o, tempo) {
            if (o.fim || o.fase === 'sorteio') return;
            const r = o.respostas.join(' · ');
            if (!r) return fechar(o, 'SEM_RESPOSTA', 'O servidor não respondeu');
            if (/sem saldo|SemCoins|SemGemas/i.test(r)) return fechar(o, 'SEM_SALDO', r);
            fechar(o, /saiu|não existe|nao existe|vendid/i.test(r) ? 'JA_SAIU' : 'RECUSADO', r);
          }

          // Depois de um aviso, espera um pouco: o outro pedido pode ainda entrar no sorteio.
          function talvezConcluir(o) {
            if (o.esperadas <= 0) depois(1500, () => concluir(o));
          }

          function evBatalha(e) {
            const k = e.k;
            if (k === 'mktSorteio') {
              const o = ofertas.get(Number(e.id));
              if (!o || o.fim) return;
              contarDisputa(o, e);
              if (e.fase === 'entrou') {
                if (o.fase === 'sorteio') return;
                anotar(o, 'com tag: entrou no sorteio');
                o.fase = 'sorteio';
                evento(o, 'NO_SORTEIO', 'Entrou no sorteio · pedido com tag');
                depois(30000, () => { if (o.fase === 'sorteio') fechar(o, 'SEM_RESPOSTA', 'O sorteio não deu resultado'); });
                return;
              }
              if (e.fase !== 'fim' || o.fechando) return;
              // Espera um instante: a última lista (com o total e quem levou) pode chegar logo depois do fim.
              o.fechando = true;
              depois(400, () => {
                const outros = o.respostas.filter(x => !x.startsWith('com tag')).join(' · ');
                const extra = outros ? ` · ${outros}` : '';
                if (e.ok) return fechar(o, 'COMPROU', `Levou no sorteio (pedido com tag)${extra}`, Number(e.qtd) || o.qtd);
                if (e.perdeu) return fechar(o, 'PERDEU', `Outro jogador levou no sorteio${extra}`);
                fechar(o, 'RECUSADO', (e.msg ? String(e.msg) : 'Não passou no sorteio') + extra);
              });
              return;
            }
            if (k === 'marketComprado') {
              if (e.sorteio) return; // o resultado já vem pelo sorteio
              let o = ofertas.get(Number(e.id));
              if (!o) o = aguardando();
              if (!o || o.fim) return;
              anotar(o, 'compra direta');
              return fechar(o, 'COMPROU', `Compra direta, sem sorteio${o.respostas.length > 1 ? ' · ' + o.respostas.slice(0, -1).join(' · ') : ''}`,
                Number(e.qtd) || o.qtd);
            }
            if (k === 'aviso' && e.msg) {
              const o = aguardando();
              if (!o) return;
              anotar(o, String(e.msg));
              talvezConcluir(o);
            }
          }

          function erro(p) {
            const o = aguardando();
            if (!o) return;
            const chave = String(p.chave || p.msg || '');
            if (chave === 'market.sorteioPerdeu') { anotar(o, chave); return fechar(o, 'PERDEU', 'Outro jogador levou no sorteio'); }
            if (chave.startsWith('market.sorteio') && !/SemCoins|SemGemas/.test(chave)) {
              anotar(o, chave);
              if (o.fase !== 'sorteio') { o.fase = 'sorteio'; evento(o, 'NO_SORTEIO', chave); }
              return;
            }
            anotar(o, String(p.msg || p.chave || 'recusado'));
            talvezConcluir(o);
          }

          // ---------- Configuração vinda do app ----------
          window.__pmSniper = {
            config(c) {
              cfg = Object.assign({}, CFG0, c || {});
              regras = new Map((cfg.regras || []).map(g => [Number(g.itemId), g]));
              clearInterval(varredura); clearInterval(pulso);
              varredura = pulso = null;
              if (cfg.observar && regras.size) {
                varredura = setInterval(() => enviar({ t: 'market.itens' }), Math.max(1500, Number(cfg.varreduraMs) || 3000));
                enviar({ t: 'market.itens' });
              }
              if (cfg.observar || cfg.comprar) {
                const info = () => post({ info: { ws: !!(ws && ws.readyState === 1), gold, orbs } });
                pulso = setInterval(info, 10000);
                info();
              }
            },
            comprar,
            sumiu,
          };
          // Página recarregada com o jogo já conectado (raro): pede a configuração.
          post({ pronto: 1 });
        })();
        """;
}
