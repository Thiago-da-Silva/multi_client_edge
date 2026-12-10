# multi_client_edge

Um "mini navegador" para Windows que abre **várias contas do mesmo site ao mesmo tempo** (até 4), cada uma isolada como se fosse um navegador diferente, em **uma única janela com abas**. Ele foi feito para jogos idle de navegador (como o PokeIdle), onde o site só deixa uma conta logada por navegador.

Ele usa o **Microsoft Edge WebView2**, o mesmo motor do Edge, já instalado no Windows e atualizado automaticamente pela Microsoft.

## Recursos

- **Até 4 contas isoladas.** Cada aba usa um perfil próprio, com cookies, localStorage, IndexedDB e cache separados e persistentes.
- **Abas ou grade 2x2**, alternando com o botão ou com `Ctrl+G`.
- **Memória.** Ao reabrir, cada conta continua logada e na página onde estava. Aba ativa, modo, tamanho e posição da janela também são restaurados.
- **Contas em 2º plano rodando a todo vapor (⚡).** Desliga o "congelamento" de timers e da renderização que os navegadores aplicam em abas escondidas. O modo economia faz as contas fora da tela pararem de desenhar e usarem menos memória.
- **Nome e cor por conta.** Basta clicar com o botão direito na aba.
- **Zoom por conta, separado para abas e grade.** Por exemplo, 100% nas abas e 60% na grade.
- **Mudo por conta**, recarregar uma conta ou todas, e barra de endereço.
- **Recarrega sozinha** se a página de uma conta travar e fechar.
- **Leve.** As contas compartilham um único processo principal do motor.

## Atalhos

| Atalho | Ação |
|---|---|
| `Ctrl+1` … `Ctrl+4` | Ir para a conta |
| `Ctrl+Tab` / `Ctrl+Shift+Tab` | Próxima / anterior |
| `Ctrl+G` | Alternar abas / grade |
| `Ctrl+M` | Mudo na conta atual |
| `Ctrl+L` | Barra de endereço |
| `F5` | Recarregar a conta atual |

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

Na primeira execução, o app pede a URL do jogo. Ela pode ser trocada depois em ⚙ → *Alterar URL do jogo*.

## Onde ficam os dados

Tudo fica na pasta `data\`, ao lado do `.exe`:

- `data\state.json`: abas, nomes, cores, zoom e janela
- `data\WebView2\`: perfis das contas (`conta1` … `conta4`), com os logins

Para fazer backup das contas, copie a pasta `data`. **Não compartilhe essa pasta**: ela contém as sessões logadas.
