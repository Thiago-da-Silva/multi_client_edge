# multi_client_edge

Um "mini navegador" para Windows que abre **várias contas do mesmo site ao mesmo tempo** (até 8), cada uma isolada como se fosse um navegador diferente, em **uma única janela com abas**. Ele foi feito para jogos idle de navegador (como o PokeIdle), onde o site só deixa uma conta logada por navegador.

Ele usa o **Microsoft Edge WebView2**, o mesmo motor do Edge, já instalado no Windows e atualizado automaticamente pela Microsoft.

## Recursos

- **Até 8 contas isoladas.** Cada aba usa um perfil próprio, com cookies, localStorage, IndexedDB e cache separados e persistentes.
- **Abrir e fechar contas na hora.** O botão **+** (ou `Ctrl+T`) abre uma conta nova ou reabre uma fechada. Para fechar, use o botão direito na aba, `Ctrl+W` ou o botão do meio do mouse. O login da conta fechada fica guardado.
- **Abas ou grade**, alternando com o botão ou com `Ctrl+G`. A grade se ajusta à quantidade de contas (2x2, 3x2, 4x2).
- **Extensões do Chrome/Edge.** O app carrega as extensões que estiverem em `data\extensions\` em todas as contas (veja abaixo).
- **Memória.** Ao reabrir, cada conta continua logada e na página onde estava. Aba ativa, modo, tamanho e posição da janela também são restaurados.
- **Leve de verdade.** Contas fora da tela ficam ocultas: não desenham nada, mas o jogo continua rodando. Num teste com 4 contas, o uso de CPU caiu de ~45% para ~4,5% do PC.
- **Limite de FPS** para a conta ativa (padrão 30) e para as outras (padrão 10). Ele vale para o loop de desenho do jogo e para as animações CSS decorativas em loop, e se ajusta no ⚙.
- **Economia máxima (⚙).** Deixa o motor frear os timers das contas escondidas, como o Edge faz com abas em 2º plano.
- **⚡ Todas desenhando.** Opcional: as contas fora da tela continuam desenhando. Gasta bem mais CPU.
- **🔴 Selo de notificação.** Quando uma conta toca um som e você não está olhando para ela, aparece um selo vermelho com a quantidade de sons na aba. O total também aparece no título da janela, e funciona mesmo com a conta no mudo.
- **Status de cada conta.** Uma bolinha na aba mostra se a conta está online, carregando, sem conexão ou com erro. Se a página falhar ou cair, ela recarrega sozinha após 5s, 15s, 30s e depois a cada 60s.
- **Notificações.** Quando uma conta toca som e você está em outra janela, o ícone pisca na barra de tarefas. Também é possível minimizar para a bandeja, perto do relógio, e receber um balão dizendo qual conta tocou som.
- **Grade com cabeçalhos.** Cada conta mostra nome, status e alertas. Duplo clique ou o botão ⤢ abre a conta em tela cheia.
- **Nome e cor por conta.** Duplo clique na aba para renomear, ou botão direito para mais opções.
- **Zoom por conta, separado para abas e grade.** Por exemplo, 100% nas abas e 60% na grade.
- **Mudo por conta**, recarregar uma conta ou todas, e barra de endereço para abrir qualquer site. Ela pode ser escondida no ⚙.
- **Interface escura**, com ícone próprio, configurações numa janela só (⚙) e ajuda de atalhos (F1).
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

## Diagnóstico de desempenho

Para descobrir o que cada conta está gastando, abra o app com `--diagnostico` e rode o medidor. Ele precisa do [Node.js](https://nodejs.org) 22 ou mais recente.

```powershell
App\PokeIdleMulti.exe --diagnostico
node tools\diagnostico.mjs 15
```

O medidor mostra, por conta, o tempo gasto com JavaScript, layout e estilo, as mensagens WebSocket por segundo, as animações e as funções que mais gastam. Nesse modo o app abre uma porta de depuração **apenas local** (127.0.0.1:9222). Use só para medir e depois reabra o app normalmente.

## Onde ficam os dados

Tudo fica na pasta `data\`, ao lado do `.exe`:

- `data\state.json`: abas, contas fechadas, nomes, cores, zoom e janela
- `data\WebView2\`: perfis das contas (`conta1`, `conta2`…), com os logins
- `data\extensions\`: extensões instaladas

Para fazer backup das contas, copie a pasta `data`. **Não compartilhe essa pasta**: ela contém as sessões logadas.
