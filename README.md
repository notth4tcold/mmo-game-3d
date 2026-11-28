# mmo-game-3d

Um protótipo multiplayer em Unity com **física de verdade**. Os jogadores são cubos que se batem, giram e levitam, e o jogo continua responsivo mesmo com lag. Ele foi feito para 3 a 4 jogadores, que podem entrar e sair a qualquer momento.

Unity: **2022.3.29f1**

> Este README é para quem já leu sobre *client-side prediction*, *server reconciliation* e *entity interpolation*, tentou fazer e não funcionou. A teoria está certa, mas os detalhes derrubam tudo. Aqui está cada ideia explicada de forma simples, onde ela está no código e os erros que quebram o resultado.

![Jogo rodando sem lag](Docs/img/jogo-sem-lag.png)

---

## Índice

1. [Como jogar](#como-jogar)
2. [Entendendo a tela](#entendendo-a-tela)
3. [O problema que estamos resolvendo](#o-problema-que-estamos-resolvendo)
4. [A ideia em 30 segundos](#a-ideia-em-30-segundos)
5. [Os conceitos, um por um](#os-conceitos-um-por-um)
6. [Erros comuns](#erros-comuns)
7. [Mapa dos arquivos](#mapa-dos-arquivos)
8. [Testes automáticos com lag](#testes-automáticos-com-lag)
9. [Builds](#builds)

---

## Como jogar

![Tela inicial](Docs/img/tela-inicial.png)

1. Abra `Assets/Scenes/SampleScene.unity` no Editor ou rode o build.
2. **Quem hospeda** clica em **Server**.
3. **Quem joga** digita o IP do servidor no campo branco e clica em **Client**.

| Onde você está | IP para digitar |
|---|---|
| No mesmo PC do servidor | `127.0.0.1` (o padrão) |
| Na mesma casa ou rede | o IP local do PC do servidor (ex.: `192.168.0.x`) |
| Pela internet | o IP público do servidor, com a porta **8888 TCP e UDP** liberada no roteador |

> Muitos roteadores **não deixam usar o IP público de dentro da própria rede** (*hairpin NAT*). Se você clica em Client e "nada acontece" na sua casa, use o IP local.

Para fazer os dois no mesmo PC, clique em **Server** e depois em **Client**.

**Controles:** WASD para andar e **espaço segurado para levitar** (sobe até uns 2,5 m e flutua).

Cliente e servidor precisam ser do **mesmo build**. Se a física for diferente, o cliente vai ser corrigido o tempo todo.

---

## Entendendo a tela

### Cores dos cubos

| Cor | O que é |
|---|---|
| 🟦 **Azul** | **Você**, do jeito que o seu cliente prevê |
| ⬜ **Cinza** | Os **outros jogadores**, do jeito que o seu cliente prevê |
| 🟥 **Vermelho** | Onde o **servidor** diz que cada jogador está (só aparece no PC que clicou em Server) |

O vermelho é a "verdade", e o azul e o cinza são o "palpite" do cliente. Quanto mais eles concordam, melhor a rede está funcionando.

**Sem lag**, o azul fica colado no vermelho (print do topo). **Com lag**, o azul fica um pouco **à frente** do vermelho:

![Jogo com 150 ms de lag e 5% de perda](Docs/img/jogo-com-lag.png)

Isso **é o comportamento certo**. O seu cliente vive no "futuro": ele mostra o resultado das suas teclas na hora, enquanto o servidor só vai receber essas teclas daqui a alguns milissegundos. Sem prediction, o cubo azul só se mexeria depois que o servidor respondesse, e o jogo pareceria travado.

### Textos em vermelho (canto superior, só no servidor)

| Texto | Significado |
|---|---|
| `Server tick` | Em qual passo da simulação o servidor está (120 por segundo) |
| `Player X active: True` | O jogador já está na simulação |
| `buffered inputs: N` | Quantos inputs desse jogador o servidor já recebeu e ainda não usou. Um valor de 2 a 15 é saudável; **0 ou negativo** quer dizer que os inputs estão chegando atrasados |

### Textos em verde (canto direito, só no cliente)

| Texto | Significado | Valor bom |
|---|---|---|
| `Fps` | Quadros por segundo | quanto mais, melhor |
| `RTT` | Tempo de ida e volta até o servidor | é o seu ping |
| `Input lead` | Quantos ticks os seus inputs chegam **antes** de o servidor precisar deles. O `target` é o alvo, que cresce sozinho se a rede oscilar | perto do `target` |
| `Tcp/Udp Bytes/Pacotes` | Quanto está sendo enviado e recebido | UDP ~120 pacotes/s |
| `Estados do servidor perdidos` | % dos pacotes do servidor que não chegaram | 0% em rede boa |
| `Tick Rate` | Ticks simulados por segundo | ~120 |

Nos dois prints, o print com lag foi tirado com **150 ± 40 ms em cada sentido e 5% de perda** (uma rede bem ruim). Mesmo assim a perda medida bate (5,23%), o lead segue o alvo (10,1 de 9,9) e a simulação continua a 120 ticks/s.

> Os botões Server/Client continuam visíveis durante o jogo. Isso não atrapalha nada.

---

## O problema que estamos resolvendo

Imagine 100 ms de ida até o servidor e 100 ms de volta.

- **Jeito ingênuo:** você aperta "frente", manda para o servidor e espera a resposta para mover o cubo. Cada tecla demora **200 ms** para fazer efeito, e o jogo parece um sabão.
- **Jeito certo:** você move o cubo **na hora** (prediction) e manda a tecla para o servidor. Quando o servidor responde, você confere se acertou. Se errou, corrige (reconciliation).

O difícil é o "confere se acertou". Para comparar, cliente e servidor precisam falar **exatamente do mesmo instante**, e é aí que quase tudo dá errado.

---

## A ideia em 30 segundos

```
CLIENTE                                     SERVIDOR (quem manda)
tick N: lê o teclado -> input N
        guarda o input N e o estado N
        envia os inputs (N-k .. N) ────────▶ guarda o input N numa fila
        já simula o tick N (não espera)     quando chega o tick N: aplica o input N e simula
                                            envia "estado no tick N+1" + "recebi até o N"
        ◀───────────────────────────────────
recebe o estado do tick S do servidor:
  compara com o que EU tinha previsto para S
  igual?     nada a fazer (o normal)
  diferente? volta para S e refaz S..agora com os inputs guardados
             (rewind + replay), e suaviza a diferença na tela
```

---

## Os conceitos, um por um

### 1. Tick fixo: a base de tudo
Cliente e servidor simulam a física em **passos iguais de 1/120 s**, numerados (tick 0, 1, 2…). O número do tick é o "relógio" que os dois compartilham. Sem isso, "o estado do tick 500" não significa a mesma coisa nos dois lados.

- A física roda manualmente com `Physics.Simulate`, e não no `FixedUpdate` automático do Unity.
- O `Update()` junta o tempo que passou e roda quantos ticks couberem. Se o PC travar, ele recupera no máximo 0,25 s, para não tentar milhares de ticks de uma vez.

📍 `Client.cs` e `Server.cs`: `Update()` e `handleTick()`

### 2. A regra de ouro do tick
> **estado(N) + input(N) = estado(N+1)**

Parece óbvio, mas errar isso por **um** tick faz o cliente comparar instantes diferentes e corrigir **sempre**, mesmo sem lag.

- O cliente guarda a "foto" do estado **antes** de aplicar o input N.
- O servidor, depois de simular o tick N, envia o estado marcado como **N+1**.

### 3. Prediction
O cliente **não espera** o servidor. Aplica o input na hora e guarda input e estado num buffer circular (1024 ticks, ~8,5 s).

📍 `Client.cs`: `handleTick()` e `simulateTick()`

### 4. Inputs repetidos (contra pacote perdido)
UDP perde pacotes. Por isso cada pacote leva **todos os inputs que o servidor ainda não confirmou** (até 64, a 1 byte cada). O servidor responde "recebi até o tick X". Se um pacote se perde, o próximo leva os mesmos inputs.

📍 `Client.cs: sendInputs()`, `Server.cs: OnClientInput()`, `ServerPlayer.cs: receiveInput()`

### 5. Reconciliation
Quando chega o estado do servidor para o tick S:
1. compara com o que o cliente previu para S (tolerância de **1 cm** na posição e **1°** na rotação);
2. se estiver igual, não faz nada (o caso normal);
3. se estiver diferente, aplica o estado do servidor e **re-simula** do tick S até agora com os inputs guardados.

Só o estado mais novo é usado, e o rewind é **um só** para todos os jogadores.

📍 `Client.cs`: `processServerState()` e `reconcile()`

### 6. Sincronizar o relógio: o que quase todo mundo esquece
O cliente precisa estar **à frente** do servidor, o suficiente para o input do tick N chegar **antes** de o servidor simular o tick N. Se chegar atrasado, o servidor tem que chutar o input (repete o último) e o cliente erra a previsão.

- **Lead:** quantos ticks de folga o input tem quando chega. É o `Input lead` da tela.
- **Alvo:** `2 + 2,5 × variação da rede`. Com uma rede mais instável, o cliente fica mais à frente.
- **Time dilation:** para ajustar, o cliente acelera ou desacelera o **próprio relógio** em até 10%, sem pulos (técnica do Overwatch e do Rocket League).
- Só dá um salto (`hardResync`) se ficar **atrás** do servidor.

📍 `Client.cs`: `updateClock()` e `hardResync()`

### 7. Os outros jogadores
O artigo do Gambetta recomenda **entity interpolation** (mostrar os outros um pouco no passado). Aqui isso **não serve**, porque os cubos se batem fisicamente: você bateria num "fantasma" do passado.

Seguindo o Rocket League, os outros jogadores também são **previstos**, repetindo o último input que o servidor mandou de cada um. Se alguém está segurando "frente", o palpite é que continua segurando.

📍 `Client.cs`: `lastInputs` em `simulateTick()`

### 8. O que você vê não é o corpo físico
O cubo que aparece na tela é outro objeto, que só segue o corpo físico. Ele faz duas coisas:

- **Interpola entre ticks.** A física anda a 120 Hz e a tela no ritmo que der (60, 47, 144 fps...). Sem isso, um quadro mostra 1 tick de movimento e o seguinte mostra 3, e o cubo treme. O cubo é desenhado entre o tick anterior e o atual, na proporção do tempo que já passou (o último passo do "Fix Your Timestep" do Gaffer).
- **Suaviza as correções.** Uma correção move o corpo físico na hora, mas o cubo desenhado fica onde estava e desliza até a posição certa, rápido no começo e nunca acima de 4 m/s, para não parecer um pulo. Só diferenças maiores que 4 m teleportam.

Os outros jogadores são previstos com a tecla **mais nova** que o servidor recebeu deles, mesmo que ainda esteja na fila para um tick futuro. Isso adianta a informação em 40 a 80 ms e reduz os erros quando alguém muda de direção.

Medido a 50 fps com 4 jogadores: na rede normal, os pulos dos outros jogadores caíram de ~3,6 para ~0,3–1 por segundo e os teleportes de ~1 por segundo para quase zero.

📍 `VisualSmoother.cs`

### 9. Física previsível
- Ligado o **Enhanced Determinism** do PhysX (`ProjectSettings/DynamicsManager.asset`).
- `sleepThreshold = 0`: um corpo "dormindo" de um lado e acordado do outro diverge.
- Movimento e levitação dependem **só do input e da física**, nunca de `Time.deltaTime`, de `Random` ou do horário.
- Cada jogador nasce num ponto separado, para ninguém nascer dentro de outro.
- Cliente e servidor ficam em **cenas de física separadas** (`LocalPhysicsMode.Physics3D`), e por isso o mesmo PC pode ser os dois.

📍 `PlayerController.cs` e `InstanciateSceneController.cs`

---

## Erros comuns

Todos já aconteceram neste projeto.

| Sintoma | Causa | Correção |
|---|---|---|
| Correção o tempo todo, mesmo sem lag | foto do estado tirada depois do input, ou tick do servidor deslocado em 1 | regra `estado(N) + input(N) = estado(N+1)` |
| Piora muito com lag e o cubo teleporta | cliente não está à frente do servidor, então os inputs chegam atrasados | sincronização de relógio + time dilation |
| Funciona às vezes e quebra do nada | código de rede mexendo em objetos do Unity fora da thread principal | `ThreadManager.ExecuteOnMainThread` |
| Cliente e servidor simulam diferente | física com tempo variável (`Update`/`FixedUpdate`) | tick fixo + `Physics.Simulate` |
| Cubo sobe em cima do outro e o bug piora | corpos nascendo um dentro do outro e forças aplicadas no tick errado | pontos de spawn separados, input só no seu tick |
| Clicar em Client e "nada acontece" | IP público usado de dentro da mesma rede (hairpin NAT) | usar `127.0.0.1` ou o IP local |
| Correção num jogador puxa os outros | um rewind separado para cada jogador | um rewind só para todos |

---

## Mapa dos arquivos

Todos em `Assets/Scripts/`, a não ser quando indicado.

| Arquivo | Para que serve |
|---|---|
| `NetConfig.cs` | **Todas as configurações** num lugar só: tick rate, porta, IP padrão, tolerâncias. Comece por aqui |
| `Client.cs` | Prediction, reconciliation e sincronização de relógio |
| `Server.cs` | A simulação oficial: recebe inputs, simula e envia o estado para todos |
| `ServerPlayer.cs` | Como o servidor vê cada jogador (fila de inputs, ponto de spawn) |
| `Player.cs` | Como o cliente vê cada jogador |
| `PlayerController.cs` | Como um input mexe o cubo (andar e levitar) |
| `VisualSmoother.cs` | Suaviza as correções na tela |
| `Inputs.cs` | As teclas de um tick, guardadas em 1 byte |
| `PlayerState.cs`, `ServerState.cs`, `StatePayload.cs` | Fotos do estado (posição, rotação, velocidade) |
| `Packet.cs` | Escreve e lê os dados dos pacotes |
| `TcpClientController.cs`, `TcpServerController.cs` | Conexão TCP (entrar, sair, spawn) |
| `UdpClientController.cs`, `UdpServerController.cs` | UDP (inputs e estados, 120 vezes por segundo) |
| `ThreadManager.cs` | Leva as mensagens da rede para a thread principal do Unity |
| `InstanciateSceneController.cs` | Botões Server/Client: cria as cenas de física separadas |
| `ServerIpField.cs` | O campo de IP da tela inicial |
| `LogViewer.cs` | Os textos de diagnóstico na tela |
| `BotInput.cs` | Jogador robô dos testes (`-bot <número>`) |
| `Assets/Editor/BuildScript.cs` | Gera os builds de Linux e Windows pela linha de comando |
| `Assets/Editor/SceneSetup.cs` | Criou o campo de IP na cena (ferramenta de uso único) |
| `Tools/nettest/nettest.py` | Testes automáticos com lag simulado |
| `Tools/nettest/screenshots.py` | Gera os prints deste README |

---

## Testes automáticos com lag

```bash
python3 Tools/nettest/nettest.py all            # build de Linux + todos os cenários
python3 Tools/nettest/nettest.py run crowd      # só um cenário
```

O script abre um servidor e vários **jogadores robôs** sem janela, simula uma rede ruim **só na porta de teste 8899** (o jogo de verdade na 8888 não é afetado) e confere se tudo ficou dentro do esperado.

| Cenário | O que testa |
|---|---|
| `baseline` | 1 jogador, sem lag: precisa ter 0 correções |
| `lag` | lag normal de internet (75 ± 15 ms, 2% de perda) |
| `crowd` | 4 robôs se batendo e levitando |
| `churn` | jogadores entrando e saindo o tempo todo |
| `combined` | servidor e cliente no mesmo PC (como clicar em Server + Client) |
| `bad` | rede ruim (150 ± 40 ms, 5% de perda) |

Requisitos: Linux, Unity CLI (`unity`) e `sudo` sem senha para o `tc` (rode `sudo -v` antes). Os logs ficam em `Builds/nettest/<cenário>/`.

Para atualizar os prints deste README:

```bash
python3 Tools/nettest/nettest.py build
python3 Tools/nettest/screenshots.py
```

O jogo abre numa tela invisível (Xvfb), então nada aparece no seu desktop. Ele usa a placa de vídeo via Vulkan, para os números da tela serem reais.

Opções de linha de comando do jogo: `-server`, `-client`, `-ip <ip>`, `-port <porta>`, `-bot <número>`, `-duration <segundos>`, `-fps <n>`.

### Modos de demonstração

Cada modo **desliga** uma técnica para você ver o que ela faz. O jogo normal não usa nenhum. Rode servidor e cliente no mesmo PC (`-server -client`) para ver os cubos vermelhos do servidor junto com os do cliente:

```bash
./mmo.x86_64 -server -client -noprediction
```

| Opção | O que mostra |
|---|---|
| `-noprediction` | O cliente só desenha o que o servidor manda: a tecla acende e o cubo demora uma ida e volta |
| `-noreconciliation` | O cliente prevê mas nunca corrige: cliente e servidor vão se separando |
| `-interpolation` | Os outros jogadores aparecem 100 ms no passado e você bate no "fantasma" |
| `-botpattern` | Um robô aperta uma sequência fixa e lenta de teclas, fácil de acompanhar |
| `-videocam` | Câmera alta vendo a arena toda, sem o menu |

As teclas apertadas aparecem no canto inferior esquerdo, para comparar o momento da tecla com o movimento do cubo. Use o modo junto com lag de verdade (ou com o `tc netem` do script de testes) para o efeito aparecer.

---

## Builds

```bash
unity run . -- -executeMethod BuildScript.BuildLinux     # Builds/Linux/mmo.x86_64
unity run . -- -executeMethod BuildScript.BuildWindows   # Builds/Windows/mmo.exe
```

Com o Editor aberto no projeto, o batch mode não consegue abrir a mesma pasta. O `nettest.py` contorna isso compilando a partir de uma cópia em `~/.cache/mmo-game-3d/mirror`.

---

## Leituras

O código segue estas fontes:
- [Gabriel Gambetta: Fast-Paced Multiplayer](https://www.gabrielgambetta.com/client-server-game-architecture.html)
- [codersblock: Client-Side Prediction With Physics In Unity](https://codersblock.org/posts/unity-client-side-prediction/)
- [Gaffer On Games](https://gafferongames.com/) (Fix Your Timestep, Networked Physics)
- Rocket League GDC: "It IS Rocket Science! The Physics of Rocket League Detailed"
