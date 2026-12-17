# multi_client_edge

Um "mini navegador" para Windows que abre **várias contas do mesmo site ao mesmo tempo** (até 8), cada uma isolada como se fosse um navegador diferente, em **uma única janela com abas**. Ele foi feito para jogos idle de navegador (como o PokeIdle), onde o site só deixa uma conta logada por navegador.

Ele usa o **Microsoft Edge WebView2**, o mesmo motor do Edge, já instalado no Windows e atualizado automaticamente pela Microsoft.

## Recursos

- **Até 8 contas isoladas.** Cada aba usa um perfil próprio, com cookies, localStorage, IndexedDB e cache separados e persistentes.
- **Abrir e fechar contas na hora.** O botão **+** (ou `Ctrl+T`) abre uma conta nova ou reabre uma fechada. Para fechar, use o botão direito na aba, `Ctrl+W` ou o botão do meio do mouse. O login da conta fechada fica guardado. Para não acumular contas, **Fechar e apagar o login** (botão direito na aba) e **Apagar conta fechada** (botão +) apagam de vez o login e os dados da conta.
- **Abas ou grade**, alternando com o botão ou com `Ctrl+G`. A grade se ajusta à quantidade de contas (2x2, 3x2, 4x2).
- **Extensões do Chrome/Edge.** O app carrega as extensões que estiverem em `data\extensions\` em todas as contas (veja abaixo). O botão **Extensões** abre as páginas delas (ex.: painel/opções) com o login da conta ativa.
- **Sniper do mercado.** Compra itens do mercado do PokeIdle quando aparecem no preço que você definir, com várias contas ao mesmo tempo. Há um histórico de cada anúncio e um aviso do Windows (veja abaixo).
- **Lives da Twitch e da Kick (pontos do canal).** Cada conta pode assistir os canais da sua lista escondido, para juntar os pontos que o PokeIdle troca por bônus. Uma janela mostra quanto cada conta farmou (veja abaixo).
- **Memória.** Ao reabrir, cada conta continua logada e na página onde estava. Aba ativa, modo, tamanho e posição da janela também são restaurados.
- **Leve de verdade.** Contas fora da tela ficam ocultas: não desenham nada, mas o jogo continua rodando. Num teste com 4 contas, o uso de CPU caiu de ~45% para ~4,5% do PC.
- **Limite de FPS** para a conta ativa (padrão 30) e para as outras (padrão 10). Ele vale para o loop de desenho do jogo e para as animações CSS decorativas em loop, e se ajusta no ⚙.
- **Economia máxima (⚙).** Deixa o motor frear os timers das contas escondidas, como o Edge faz com abas em 2º plano. Os timers curtos das **extensões** continuam pontuais: o app conta o tempo e avisa a página, então extensões que agem na hora exata não chegam atrasadas.
- **⚡ Todas desenhando.** Opcional: as contas fora da tela continuam desenhando. Gasta bem mais CPU.
- **🔴 Selo de notificação.** Quando uma conta toca um som e você não está olhando para ela, aparece um selo vermelho com a quantidade de sons na aba. O total também aparece no título da janela, e funciona mesmo com a conta no mudo.
- **Status de cada conta.** Uma bolinha na aba mostra se a conta está online, carregando, sem conexão ou com erro. Se a página falhar ou cair, ela recarrega sozinha após 5s, 15s, 30s e depois a cada 60s.
- **Notificações.** Quando uma conta toca som e você está em outra janela, o ícone pisca na barra de tarefas. Também é possível minimizar para a bandeja, perto do relógio, e receber um balão dizendo qual conta tocou som.
- **Grade com cabeçalhos.** Cada conta mostra nome, status e alertas. Duplo clique ou o botão ⤢ abre a conta em tela cheia.
- **Nome e cor por conta.** Duplo clique na aba para renomear, ou botão direito para mais opções.
- **Zoom por conta, separado para abas e grade.** Por exemplo, 100% nas abas e 60% na grade.
- **Mudo por conta**, recarregar uma conta ou todas, e barra de endereço para abrir qualquer site. Ela pode ser escondida no ⚙.
- **Interface escura e moderna**: abas em pílula, botões agrupados, barra de endereço compacta, menus arredondados, configurações numa janela só (⚙) e ajuda de atalhos (F1).
- **Leve.** As contas compartilham um único processo principal do motor, e a interface só redesenha quando algo muda.

## Atalhos

| Atalho | Ação |
|---|---|
| `Ctrl+1` … `Ctrl+8` | Ir para a conta |
| `Ctrl+T` | Abrir conta nova / reabrir fechada |
| `Ctrl+W` | Fechar a conta atual |
| `Ctrl+Tab` / `Ctrl+Shift+Tab` | Próxima / anterior |
| `Ctrl+G` | Alternar abas / grade |
| `Ctrl+M` | Mudo na conta atual |
| `Ctrl+L` | Ir para a barra de endereço |
| `F5` | Recarregar a conta atual |
| `Ctrl+Shift+R` | Recarregar todas as contas |
| `Ctrl+,` | Configurações |
| `F1` | Lista de atalhos |

## Requisitos

- Windows 10 ou 11
- [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/), que já vem no Windows 11 e na maioria dos Windows 10
- [.NET 10 SDK](https://dotnet.microsoft.com/download), para compilar

## Compilar e rodar

```powershell
cd src
dotnet publish -c Release -o ..\App
..\App\PokeIdleMulti.exe
```

Na primeira execução, o app pede a página inicial (URL do jogo). Ela pode ser trocada depois no ⚙.

## Extensões

O app carrega extensões desempacotadas que estiverem em `App\data\extensions\<pasta>` (cada uma com o seu `manifest.json`). Para instalar ou atualizar uma extensão da Chrome Web Store, feche o app e rode o script com o id dela (o fim do endereço da extensão na loja):

```powershell
powershell -ExecutionPolicy Bypass -File tools\instalar-extensao.ps1 <id-da-extensao>
```

Para remover, apague a pasta da extensão. As extensões ficam junto com os dados do usuário e **não vão para o git**. Extensões com interface na barra do navegador (ícone e popup) podem não funcionar, porque o app não tem essa barra. As que agem dentro da página funcionam normalmente.

## Lives (pontos do canal)

No PokeIdle, assistir os canais oficiais na Twitch e na Kick rende pontos do canal, que viram bônus de XP, captura e shiny no jogo. O botão **Lives** cuida disso por conta:

1. **Entrar na Twitch / na Kick nesta conta…**: faz o login com a conta ativa (cada conta do jogo tem o seu login).
2. **Canais e contas…**: a lista de canais (um por linha, em ordem de preferência), quantas lives por plataforma (1 ou 2; a Twitch só conta 2 ao mesmo tempo) e quais contas assistem. **Assistir em todas as contas logadas** marca de uma vez só as contas que têm login.
3. O app confere a cada 3 minutos quem está ao vivo e abre os primeiros canais da lista. Quando uma live acaba ou faz raid, entra o próximo.

Para gastar o mínimo, cada live roda **escondida, sem som, sem chat e em 160p**, só com o player oficial (sem o resto do site), num navegador separado do jogo, sem imagens, propagandas e rastreadores. Com 4 lives, o gasto medido ficou em ~1–2% de CPU. O baú de bônus da Twitch (+50) é pego sozinho. Os resgates são feitos por você: clique no canal no menu Lives para abri-lo com o login da conta.

**Pontos por conta…** abre uma janela com cartões de totais e a lista de canais: o saldo de cada conta nos canais que ela assistiu, quanto entrou **hoje** (zera à meia-noite) e o total **farmado**. Resgates não descontam. Os saldos são lidos direto da Twitch e da Kick, a cada 10 minutos, e só dos canais assistidos no dia.

## Sniper do mercado

O botão **Sniper** abre o painel do sniper:

1. **Adicionar itens**: escolha os itens (com foto e busca) e, para cada um, o **teto em coins e em gemas** e a quantidade a comprar. A quantidade pode ser **sem limite**. **Remover** mostra a lista toda marcada: desmarque o que quer tirar.
2. **Contas que compram**: as contas marcadas tentam comprar. Só **uma conta olha o mercado** (a cada 2, 3, 5 ou 10 s). Quando ela acha um anúncio no teto, avisa as outras, que disparam o pedido no instante em que o anúncio libera. Assim o mercado não é consultado 4x mais do que o necessário. Se essa conta fechar, outra assume.
3. **Dividir anúncios** faz cada anúncio ir para uma conta só, em vez de todas tentarem o mesmo.
4. **Avisar no Windows** mostra um balão quando um anúncio no seu teto aparece (uma vez por anúncio). Clicar no balão abre o histórico.

O painel tem duas páginas, **Itens** e **Histórico**, com cartões no topo: compras do dia, sorteios perdidos, anúncios que já tinham saído, acerto por anúncio (comprados ÷ comprados + sorteios perdidos) e coins/gemas gastos. Os números contam **anúncios**, não tentativas: "1 (4)" quer dizer 1 anúncio e 4 tentativas.

O histórico mostra uma linha por anúncio com o resultado de cada conta. Quando há sorteio da liberação, ele mostra **quantos jogadores pediram**, quantas eram contas suas e **quem levou**. O histórico fica em `data\sniper-historico.json`.

## Diagnóstico de desempenho

Para descobrir o que cada conta está gastando, abra o app com `--diagnostico` e rode o medidor. Ele precisa do [Node.js](https://nodejs.org) 22 ou mais recente.

```powershell
App\PokeIdleMulti.exe --diagnostico
node tools\diagnostico.mjs 15
```

O medidor mostra, por conta, o tempo gasto com JavaScript, layout e estilo, as mensagens WebSocket por segundo, as animações e as funções que mais gastam. Nesse modo o app também grava, a cada 5 segundos, a CPU e a memória de cada processo (jogo e lives) em `data\diagnostico-processos.log`. Ele abre portas de depuração **apenas locais** (127.0.0.1:9222 para o jogo e 9223 para as lives). Use só para medir e depois reabra o app normalmente.

## Onde ficam os dados

Tudo fica na pasta `data\`, ao lado do `.exe`:

- `data\state.json`: abas, contas fechadas, nomes, cores, zoom, janela, canais das lives e pontos
- `data\WebView2\`: perfis das contas (`conta1`, `conta2`…), com os logins
- `data\Lives\`: navegador das lives, com os logins da Twitch e da Kick de cada conta
- `data\extensions\`: extensões instaladas
- `data\sniper-historico.json` e `data\sniper-icones\`: histórico e fotos dos itens do sniper

Para fazer backup das contas, copie a pasta `data`. **Não compartilhe essa pasta**: ela contém as sessões logadas.
