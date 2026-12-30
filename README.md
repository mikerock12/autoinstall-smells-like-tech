# AutoInstall — Smells Like Tech

Aplicação para automatizar o pós-formatação de computadores com Windows 10/11.

O técnico escolhe o que deseja executar em uma única tela e o programa cuida de atualizações, instalações, reinicializações e retomada do processo.

![Tela de escolha](docs/tela-1-escolha.png)

## O que automatiza

### Windows Update

- atualizações obrigatórias e opcionais;
- drivers;
- Microsoft Update;
- instalação de atualizações exclusivas separadamente;
- reinicialização automática quando necessária;
- retomada do ponto salvo após o logon;
- novas rodadas até não restarem atualizações ou atingir o limite de segurança.

A busca é assíncrona, cancelável e tem limite de 6 minutos por tentativa, com
atualização a cada segundo mostrando o tempo decorrido e o **ping real com os
servidores da Microsoft**. Na versão **2.9.0**, tanto o download quanto a
instalação percorrem as atualizações **uma por vez** (item a item), exibindo na
tela:

- barra geral e barra individual do item em andamento;
- **ping em tempo real** até os servidores da Microsoft (`download.windowsupdate.com` / `fe2.update.microsoft.com`);
- **velocidade real de download** (MB/s ou KB/s) e bytes baixados/total;
- **status real da fase** (inicializando, baixando, verificando integridade, preparando instalação, instalando) e **tempo estimado (ETA)** individual e geral, sem exibir estimativas falsas quando uma etapa está processando internamente.

Cada item baixado tem até **3 tentativas** com limite de **3 minutos sem avanço**
de bytes; uma atualização com problema não derruba nem trava o restante da fila.
Instalações em andamento continuam sendo aguardadas sem encerramento forçado. Se
o agente não confirmar o cancelamento em 60 segundos ou a comunicação com uma
operação ativa for perdida, as etapas seguintes ficam suspensas e o estado é
preservado. Falhas entram no relatório; um erro de consulta não significa que o
Windows está atualizado. Reinícios ocorrem somente quando solicitados pelo
agente, com limite de oito rodadas/reinicializações.

Na versão 2.4.1, a ausência de metadados de um item (`0x80248007`) não repete
nem descarta o download inteiro. A confirmação e o resultado detalhado são
tratados por atualização: somente downloads confirmados pelo agente entram na
instalação, enquanto os demais permanecem pendentes com o erro no relatório.
A leitura dos resultados de instalação também é isolada por item.

### Preparo dos instaladores

Executado antes de qualquer instalação, porque instalador desatualizado é a
maior causa de falha:

- atualização do winget pela API da Microsoft Store;
- atualização do cliente da Loja, de que depende a fonte `msstore`;
- `winget source update` para renovar o catálogo local de manifestos;
- localização do winget por caminho absoluto, sem substituir o PATH do processo;
- limpeza do cache de instaladores em `%TEMP%\WinGet`.

O catálogo de manifestos é o ponto crítico: quando o fabricante republica o
instalador, o hash em cache fica defasado e a instalação falha com
`0x8A150011`. Renovar o catálogo antes resolve a causa; o *fallback* por
`--ignore-security-hash` continua como segunda linha de defesa.

![Preparo dos instaladores](docs/tela-3-preparo.png)

### Interface e janela (versão 2.6.0)

- **Cabeçalho padronizado** no mesmo estilo escuro/laranja do aplicativo, com botões de minimizar, maximizar/restaurar e fechar, arraste pela barra superior e duplo clique para maximizar/restaurar.
- **Ajuste automático à tela e redimensionamento pelos cantos e bordas**: todas as telas (escolha, progresso, reinicialização e relatório) acompanham o tamanho da janela, expandindo o catálogo para até 3 colunas em monitores largos.
- **Memória da janela**: grava em `%ProgramData%\SmellsLikeTech\AutoInstall\janela.json` se foi fechada maximizada ou restaurada, junto com a posição e o tamanho na tela (reajustando automaticamente caso o monitor anterior não esteja conectado). Em `--preview`, nada é lido nem gravado.
- **Ícones e descrição ao passar o mouse**: cada um dos 165 aplicativos exibe um ícone próprio ao lado do nome e mostra sua breve descrição, categoria, disco escolhido e via de instalação em tooltip estilizado ao parar o mouse sobre o item.
- **Escolha do disco por aplicativo (`⋯`)**: cada aplicativo tem um selo de disco e o botão de três pontinhos (`⋯`) para escolher em qual disco local NTFS será instalado. O disco padrão é o **C:**; ao escolher outro disco (como **D:**), o AutoInstall passa o destino (`D:\Program Files\<App>`) pelo `--location` do winget ou argumentos silenciosos de MSI/Inno Setup/NSIS, com fallback transparente quando o instalador do fabricante só aceita o disco do sistema (como o Microsoft 365 Click-to-Run).

### Instalação de programas

Catálogo por categorias com múltiplas estratégias de instalação:

- winget;
- Microsoft Store;
- instalador oficial;
- script oficial do fabricante;
- Office Deployment Tool;
- release oficial no GitHub, para projetos de código aberto fora do winget.

A instalação é validada pelo estado real do sistema, e não apenas pelo código de saída do instalador.

São **165 aplicativos em 24 categorias**, com busca por nome, descrição ou
finalidade (sem distinção de acentos) e filtro por categoria:

- uso geral: navegadores, compactadores, documentos, PDF e digitalização,
  comunicação, produtividade, nuvem e utilitários;
- estudantes e pesquisadores: Anki, calibre, Zotero e GeoGebra;
- criação: imagem, vídeo, música, produção de áudio, 3D, CAD e eletrônica;
- desenvolvedores e técnicos: desenvolvimento, acesso remoto, redes,
  diagnóstico e manutenção;
- outros públicos: jogos, segurança, inteligência artificial e acessibilidade
  (NVDA e Balabolka);
- código aberto em Rust (versão 2.5.0): o editor vetorial **TraceDraw**
  (MIT/Apache-2.0) e o pacote **Craft da ArtCraft** (Apache-2.0) — ArtCraft,
  ArtCraft Launcher, Craft Anything, PhotoCraft, LightCraft, VectorCraft,
  DesignCraft, FigCraft, WordCraft, GridCraft, DeckCraft, PdfCraft, FilmCraft,
  EffectCraft, AniCraft, SoundCraft, CADCraft, MaterialCraft e TextureCraft,
  distribuídos nas categorias correspondentes. São projetos em fase alfa/beta.

Dezesseis apps Craft saem pelo winget (`ArtCraft.*`). TraceDraw, FigCraft,
AniCraft e ArtCraft Launcher ainda não estão no winget: o AutoInstall consulta a
última release **estável** do repositório oficial no GitHub, escolhe o
instalador Windows x64, só aceita download servido pelo GitHub, confere o
SHA-256 publicado pelo GitHub (sem ele a instalação é recusada) e instala em
silêncio. A confirmação vem do registro de desinstalação do Windows. FigCraft e
AniCraft são instalados para todos os usuários; o ArtCraft Launcher só tem
instalação por usuário e fica no perfil de quem executou o AutoInstall. Esses
quatro não entram no `winget upgrade --all`; o próprio app ou o Launcher cuida
das atualizações.

**Todos visíveis** e **Limpar visíveis** afetam apenas o resultado do filtro;
escolhas em outras categorias permanecem marcadas. Limpe a busca e selecione
**Todas as categorias** para aplicar esses botões ao catálogo inteiro.
**Recomendados** restaura a seleção padrão do catálogo. Os novos aplicativos
ficam desmarcados por padrão. Contas, licenças e configurações específicas de
cada aplicativo continuam sendo necessárias quando aplicável.

### Jogos por porte do PC, sem Steam e por idade (versão 2.8.0)

![Jogos com classificação indicativa](docs/tela-6-jogos.png)

São 48 jogos em quatro categorias, todos desmarcados por padrão:

- **Low** (PC simples), **Medium** (placa de entrada, até a classe GTX 1060) e
  **High** (GTX 1660/RTX 2060 ou melhor): dez jogos gratuitos em cada faixa,
  separados pela placa que o fabricante recomenda;
- **Populares sem Steam**: Roblox, Free Fire, Minecraft, Fortnite, Fall Guys,
  Rocket League, Subway Surfers, Brawl Stars, Clash Royale e outros. O Minecraft
  é o único pago: o AutoInstall instala apenas o iniciador oficial.

**Classificação indicativa.** Cada jogo mostra um selo com a classificação
brasileira (L, 6, 10, 12, 14, 16 ou 18), que também aparece na dica, na busca
("16 anos") e no relatório. O botão **Jogos por idade** marca de uma vez os jogos
sem Steam permitidos para a idade escolhida e desmarca os que passam dela. Fontes:
páginas da Steam e do Google Play no Brasil, conferidas em dezembro de 2026;
quando divergem, vale a mais alta. O selo **?** indica classificação não
confirmada. As classificações mudam: confirme na loja em caso de dúvida.

**O que fica pronto sozinho.** Jogos com instalador próprio são instalados em
silêncio e conferidos na máquina. League of Legends, VALORANT, Warframe e
Minecraft instalam só o iniciador; o restante é baixado na primeira abertura, e o
relatório avisa. Jogos distribuídos por um cliente (Steam, Epic
Games, Google Play Games ou BlueStacks) exigem a conta do dono do PC: o
AutoInstall instala o cliente em silêncio e deixa, na pasta **Jogos gratuitos** da
área de trabalho, um atalho que abre a instalação do jogo. O relatório diz que
falta confirmar e nunca chama esse jogo de "instalado". O Free Fire e o Brawl
Stars não estão no Google Play Games para PC no Brasil e por isso usam o
BlueStacks.

`tools/bancada-jogos.ps1` instala itens de verdade pelo código do AutoInstall e só
deve rodar em máquina descartável; o workflow **Bancada** faz isso no GitHub.

### Atualização do software instalado e anti-travamento (versões 2.7.0 e 2.9.0)

- aplicativos da Microsoft Store pela mesma via do botão **Atualizar todos** da Loja,
  agora com acompanhamento **item a item** (nome do app, estado real como *Baixando*,
  *Instalando*, *Aguardando na fila*, bytes/velocidade, barra individual, tempo
  estimado e ping Microsoft). Itens pausados pela Loja são retomados automaticamente;
  itens presos sem avanço são cancelados e reenviados até 2 vezes (90s preso sozinho
  em *Aguardando na fila* ou 180s sem avanço em download/instalação), e se persistirem
  travados são registrados e pulados para que um único pacote nunca prenda a fila por
  meia hora;
- programas de desktop pelo winget, **um pacote por vez**, pelo id exato e pela
  origem (`winget upgrade --id <id> --exact --source <origem>`), também com barra
  individual, fase atual, velocidade de download, ETA e vigilância contra travamentos
  (encerra e tenta novamente caso um instalador ou download fique sem atividade).
- downloads diretos (site oficial e releases do GitHub) também exibem velocidade e
  ETA em tempo real e contam com watchdog de 90s sem recebimento de bytes com até
  3 tentativas automáticas.

A lista de pendências vem de `winget list --upgrade-available --include-unknown`
e é lida pelas colunas do cabeçalho (português ou inglês); nomes com caracteres
largos são lidos pelo fim da linha. Em relação ao antigo `upgrade --all` em até
cinco passadas:

- pacotes que **exigem segmentação explícita** (como o Android Studio) são
  pulados pelo `--all` e prendiam o laço até o limite; agora são atualizados
  pedidos pelo id;
- pacotes de **versão desconhecida** eram reinstalados a cada passada, porque o
  winget nunca consegue provar que atualizaram; agora são tentados uma vez e
  aparecem no relatório como não verificáveis;
- cada pacote tem a sua linha no relatório (versão anterior → nova, ou o
  motivo e o código do winget);
- falha de rede (15 s) ou programa em uso (30 s) ganha uma nova tentativa;
  hash de manifesto desatualizado (`0x8A150011`) repete sem essa conferência,
  como na instalação; `0x8A15004F` repete com `--include-unknown`;
- o App Installer é atualizado por último, para não trocar o winget no meio;
- `0x8A150114` é registrado como atualização feita pelo próprio aplicativo,
  sem reinstalação forçada; códigos de reinício (`0x8A150109`/`0x8A15010A`/
  `0x8A15010B`, `3010`, `1641`) avisam que o Windows precisa reiniciar;
- pacotes com **pin** são mantidos: o pin é escolha de quem usa a máquina;
- uma segunda rodada pega o que surgiu depois da primeira, e a verificação
  final classifica o que restou: pendente, versão desconhecida ou atualizado
  pelo fabricante.

Se a tabela não puder ser lida com segurança (idioma inesperado, id truncado,
total anunciado diferente do lido ou erro do winget), o AutoInstall usa o
`winget upgrade --all --include-unknown` uma única vez e não declara "tudo em
dia" a partir de uma lista que não entendeu.

### Como a máquina fica no fim (versão 2.9.0)

Opção **"Sou ousado"**, marcada por padrão:

| | Marcado | Desmarcado |
| --- | --- | --- |
| Plano de energia | Desempenho máximo permanente: discos, suspensão e hibernação nunca desligam | Equilibrado (padrão do Windows) |
| Monitor | Desliga **apenas o monitor** após 15 minutos de inatividade (sem protetor de tela) | Padrão do plano Equilibrado |

Desligar apenas o monitor em 15 minutos mantém o computador em desempenho máximo
o tempo todo, preserva a vida útil dos monitores (evitando desgaste e *burn-in*)
e economiza energia elétrica sem suspender nem hibernar a máquina.

## Stack

C# · .NET Framework · WinForms · Windows Update COM API · winget · Microsoft Store API · PowerShell

## Fluxo de execução

```text
Escolha
   │
   ├── Windows Update
   ├── Instalar programas
   ├── Atualizar programas existentes
   └── Sou ousado (como a máquina fica no fim)
             │
             ▼
    preparo dos instaladores
   (quando há algo a instalar)
             │
             ▼
       execução automática
             │
       reinicia se necessário
             │
       retoma do estado salvo
             │
             ▼
    energia (monitor 15 min)
             │
             ▼
          relatório
```

| Execução | Relatório |
| --- | --- |
| ![Progresso](docs/tela-4-progresso.png) | ![Relatório](docs/tela-5-relatorio.png) |

## Algumas decisões técnicas

### Atualização sem interromper operações críticas

Pausar ou parar é respeitado entre itens. Um instalador em execução não é encerrado abruptamente.
Na busca e no download do Windows Update, **Parar** solicita cancelamento ao
agente; a pausa aguarda o fim da operação atual. Entre lotes e atualizações
exclusivas, ambos os comandos são respeitados antes de iniciar a próxima parte.

### Persistência entre reinicializações

O estado da execução é salvo antes do reboot. Uma tarefa agendada reabre a aplicação e o processo continua do ponto correto.

### Office pelo ODT

O Microsoft 365 é instalado pelo Office Deployment Tool com configuração explícita e a presença real do Click-to-Run é verificada ao final.

### Estratégias de fallback

Quando uma via de instalação falha, o catálogo pode tentar outra fonte oficial definida para aquele programa.

## Como compilar

```bat
build.bat
```

O projeto utiliza o compilador do .NET Framework presente no Windows e gera um executável para uso em bancada.

### Verificações

```powershell
.\tools\testar.ps1
.\tools\testar.ps1 -WindowsUpdateLocal
.\tools\verificar-catalogo.ps1
```

O primeiro comando testa as esperas, cancelamentos, catálogo, filtros, seleção
e compatibilidade do estado salvo; também renderiza a tela em PNG dentro de
`bin`. O segundo acrescenta uma busca COM somente de leitura no cache local,
sem downloads, instalações, registro de serviços ou mudanças de energia.
O terceiro consulta os IDs no repositório oficial `microsoft/winget-pkgs`
e requer GitHub CLI autenticado e acesso à rede. Existência do manifesto não
substitui o teste do instalador em cada versão/arquitetura do Windows.

Consulte [o diagnóstico e a validação do Windows Update](docs/windows-update.md).

## Uso

```text
AutoInstall.exe
AutoInstall.exe --resume
AutoInstall.exe --preview
```

`--resume` é usado pela retomada automática após reinicialização.

`--preview` demonstra as telas com dados fictícios. Não lê nem grava o estado
salvo, o log ou qualquer configuração da máquina.

## Autor

**Maicon Nunes** — Smells Like Tech Informática  
[GitHub](https://github.com/mikerock12) · [Site](https://www.smellsliketech.com.br)


## Portal e publicações

Demonstração, recursos e download da última versão: [Softwares SLT](https://softwares.smellsliketech.com.br/apps/autoinstall/).

Cada merge em `main` passa pelo CI e gera uma nova release estável com SHA-256. O portal consulta a release mais recente automaticamente (cache de até cinco minutos). Código-fonte é mantido neste repositório; o projeto central apenas o referencia como submódulo.

Recomendados: Google Chrome, 7-Zip, Microsoft 365, Adobe Reader, WhatsApp, Telegram, VLC Media Player e K-Lite Codec Pack **Mega**. Microsoft 365 requer licença.
