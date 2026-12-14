# mmo-game-3d

Protótipo multiplayer em **Unity 6.7 LTS (6000.7.0f1)**. Até oito jogadores controlam cubos que andam, levitam e colidem. O cliente prevê o movimento para responder aos controles enquanto o servidor simula o estado oficial da partida.

![Jogo rodando sem lag](Docs/img/jogo-sem-lag.png)

- [Como jogar](#como-jogar)
- [Linha de comando](#linha-de-comando)
- [Como a rede funciona](#como-a-rede-funciona)
- [Entendendo a tela](#entendendo-a-tela)
- [Mapa dos arquivos](#mapa-dos-arquivos)
- [Leituras](#leituras)

## Como jogar

1. No Unity, abra [SampleScene](Assets/Scenes/SampleScene.unity) e pressione **Play**. Se já tiver gerado um build, abra o executável.
2. Na máquina que hospeda a partida, clique em **Server**.
3. Digite o endereço do servidor no campo de IP e clique em **Client**. Para hospedar e jogar no mesmo processo, clique nos dois botões nessa ordem.

Use **WASD** para andar e segure **Espaço** para levitar. Use o mesmo build no cliente e no servidor.

| Onde está o servidor | Endereço para o cliente |
|---|---|
| No mesmo PC | `127.0.0.1`, o padrão |
| Na mesma rede | O IP local do PC do servidor, como `192.168.0.10` |
| Em outra rede | O IP público do servidor, com encaminhamento das portas TCP e UDP no roteador quando necessário |

A porta padrão é **8888** para TCP e UDP. Se estiver na mesma rede do servidor, use o IP local.

![Tela inicial com os botões Server e Client e o campo de IP](Docs/img/tela-inicial.png)

### Gerar o build

No Unity, abra **File → Build Profiles**, selecione um perfil para Linux ou Windows e clique em **Build**. [SampleScene](Assets/Scenes/SampleScene.unity) abre o menu. [PhysicsTest](Assets/Scenes/PhysicsTest.unity) é a arena que o jogo carrega para a simulação. As duas cenas já estão na lista de build.

Salve em `Builds/Linux/mmo.x86_64` ou `Builds/Windows/mmo.exe`. Os exemplos abaixo são para Linux e partem da raiz do projeto.

## Linha de comando

Abra um servidor e um jogador local no mesmo processo:

```bash
./Builds/Linux/mmo.x86_64 -server -client
```

Para entrar numa partida em outra máquina, rode `./Builds/Linux/mmo.x86_64 -client -ip 192.168.0.10` com o IP do servidor.

| Opção | Efeito |
|---|---|
| `-server` | Inicia o servidor ao abrir o executável. |
| `-client` | Inicia o cliente ao abrir o executável. |
| `-ip <endereço>` | Define o destino do cliente. O padrão é `127.0.0.1`. |
| `-port <porta>` | Define a porta TCP e UDP. Use o mesmo número no servidor e nos clientes. O padrão é `8888`. |
| `-bot [seed]` | Controla o jogador do cliente automaticamente. A seed padrão é `1`. |
| `-lag <ms>` | Adiciona latência UDP ao cliente, em milissegundos de ida e volta. O padrão é `0`. |
| `-duration <segundos>` | Encerra o processo após esse tempo, contado desde a inicialização do cliente. |
| `-fps <n>` | Define o FPS alvo, por padrão `120`. Cada passo da física continua com duração de 1/120 s. |

### Jogar com bots

Com o servidor rodando, abra um processo cliente por bot. Este comando abre seis bots locais sem janela por 30 segundos. As três opções `-batchmode`, `-nographics` e `-logFile` pertencem ao Unity.

```bash
for seed in 1 2 3 4 5 6; do
    ./Builds/Linux/mmo.x86_64 -batchmode -nographics -client -bot "$seed" \
        -duration 30 -logFile "/tmp/mmo-bot-$seed.log" &
done
wait
```

A seed é um número inteiro que inicializa o sorteio de movimentos. Variar a seed dá aos bots sequências diferentes. Humanos e bots ocupam as mesmas oito vagas do servidor.

### Simular latência

Com um servidor local rodando, abra um bot com 150 ms extras de ida e volta:

```bash
./Builds/Linux/mmo.x86_64 -client -bot 1 -lag 150
```

Esse cliente espera 75 ms antes de enviar cada pacote UDP e 75 ms antes de processar cada pacote UDP recebido. O atraso se soma à latência real e aparece no `RTT` do cliente. O TCP e as conexões dos outros clientes seguem no ritmo normal. A flag também funciona com teclado.

Use um valor inteiro. `0` desliga a simulação. Valores acima de 4266 ms são limitados a metade do histórico de ticks.

### Modos de demonstração

Rode primeiro com `-server -client -lag 150` e depois repita com uma das opções abaixo. Na mesma janela você vê o cubo azul do cliente e o vermelho do servidor.

| Opção | O que observar |
|---|---|
| `-noprediction` | O cubo do cliente só se move quando chega o estado do servidor. Compare quando a tecla acende e quando o cubo reage. |
| `-noreconciliation` | O cliente mantém a previsão e pula a reconciliação normal. Os cubos podem se afastar. O ajuste quando o servidor está à frente continua ativo. |
| `-interpolation` | Os outros jogadores são posicionados 12 ticks, ou 100 ms, atrás do estado mais recente recebido. Entre com um segundo jogador ou bot e tente colidir com ele. |

A opção `-interpolation` muda como os **outros jogadores** são posicionados na simulação do cliente. A interpolação visual entre ticks já funciona no modo padrão.

## Como a rede funciona

O TCP cuida da conexão, da entrada e da saída dos jogadores. O UDP transporta os comandos e os estados da partida. As mensagens que mexem nos objetos do Unity passam para a thread principal pelo [ThreadManager](Assets/Scripts/ThreadManager.cs).

### Do input à correção

Cliente e servidor simulam em passos fixos de **1/120 s** com `PhysicsScene.Simulate`. Cada um tem sua própria cena de física, o que permite rodar os dois no mesmo processo. O `Update()` acumula até 0,25 s e executa os ticks que couberem.

**Estado no início de N + input de N = estado no início de N+1.** Essa é a regra para ler [Client.handleTick](Assets/Scripts/Client.cs) e [Server.handleTick](Assets/Scripts/Server.cs).

1. **Previsão.** No início do tick N, o cliente guarda o input e um [StatePayload](Assets/Scripts/StatePayload.cs) com o estado local dos corpos. Em seguida já simula o movimento. Os buffers guardam até 1024 ticks.
2. **Envio.** O cliente transmite por UDP o input atual e os recentes ainda sem confirmação, até 64 por pacote. O servidor pode recuperar um input perdido pelo pacote seguinte. Se não tiver o input quando precisa simular o tick, repete o último.
3. **Simulação oficial.** Depois de simular N, o servidor envia o estado marcado como N+1 e informa o tick mais recente de input recebido de cada jogador. Esse input ainda pode estar na fila.
4. **Reconciliação.** O cliente compara o estado recebido com o que guardou para aquele mesmo tick. Se faltar o snapshot ou se a diferença passar de 1 cm na posição ou 1° na rotação, aplica o estado do servidor e refaz os ticks seguintes. O replay refaz a física da cena inteira para recalcular as colisões juntas.

### Relógio, outros jogadores e desenho

- **Relógio.** O cliente tenta enviar os inputs com alguns ticks de antecedência. Ele mede a folga pelo último input confirmado e pelo tick do servidor. Com mais variação na chegada dos inputs, sobe a folga alvo. O cliente ajusta o intervalo entre ticks em até 10% e pode pular ticks se os inputs ficarem atrasados. Veja `updateClock()` e `hardResync()` em [Client.cs](Assets/Scripts/Client.cs).
- **Outros jogadores.** No modo padrão, o cliente também prevê os cubos remotos. Para cada um, repete o input mais recente incluído no estado do servidor, mesmo quando esse input ainda estiver na fila.
- **Desenho.** O [VisualSmoother](Assets/Scripts/VisualSmoother.cs) desenha o cubo entre a posição anterior e a atual da física. Quando há uma correção, ele reduz gradualmente a diferença visual. A posição usada nas colisões é atualizada na hora.
- **Física.** O projeto ativa Enhanced Determinism no PhysX, usa pontos de spawn separados e desativa o repouso automático dos corpos com `sleepThreshold = 0`.

## Entendendo a tela

| Cor | O que aparece |
|---|---|
| Azul | O jogador local na simulação do cliente. |
| Cinza | Os outros jogadores na simulação do cliente. |
| Vermelho | Os jogadores na simulação do servidor, visíveis no processo que hospeda a partida. |

Com latência, o cubo azul pode aparecer à frente do vermelho porque o cliente já aplicou o input que o servidor ainda vai simular.

![Cliente e servidor lado a lado com latência simulada](Docs/img/jogo-com-lag.png)

- **Servidor.** `Server tick` mostra o passo atual e `buffered inputs` estima a folga de inputs por jogador. `active` indica que o jogador entrou na simulação.
- **Cliente.** `RTT` estima o tempo de ida e volta. `Input lead` mostra a folga média e o alvo em ticks. `Tick Rate` mede os ticks simulados por segundo e `Fps` mede os quadros desenhados por segundo.

## Mapa dos arquivos

Os 21 scripts C# do jogo ficam em [Assets/Scripts](Assets/Scripts). A pasta `Assets/TextMesh Pro` contém os recursos e exemplos importados do TextMesh Pro, incluindo as fontes usadas no menu.

| Arquivo | Responsabilidade |
|---|---|
| `InstantiateSceneController.cs`, `ServerIpField.cs` | Menu, campo de IP e criação das cenas de física. |
| `NetConfig.cs` | Porta, IP padrão, ticks, tolerâncias e leitura de argumentos. |
| `Client.cs`, `Server.cs` | Previsão, reconciliação e relógio no cliente. Simulação oficial e envio de estados no servidor. |
| `Player.cs`, `ServerPlayer.cs`, `PlayerController.cs` | Jogadores do cliente e do servidor, fila de inputs e movimento dos cubos. |
| `Inputs.cs`, `BotInput.cs` | Comandos de teclado ou bot para cada tick. |
| `PlayerState.cs`, `ServerState.cs`, `StatePayload.cs` | Estado de um jogador, estado enviado pelo servidor e snapshot guardado pelo cliente. |
| `Packet.cs`, `ThreadManager.cs` | Leitura e escrita dos pacotes, e despacho para a thread principal. |
| `TcpClientController.cs`, `TcpServerController.cs`, `UdpClientController.cs`, `UdpServerController.cs` | Transporte TCP e UDP nos dois lados. |
| `VisualSmoother.cs`, `LogViewer.cs` | Suavização dos cubos e diagnóstico na tela. |

## Leituras

- [Gabriel Gambetta — Fast-Paced Multiplayer](https://www.gabrielgambetta.com/client-server-game-architecture.html)
- [codersblock — Client-Side Prediction With Physics In Unity](https://codersblock.org/posts/unity-client-side-prediction/)
- [Gaffer On Games — Fix Your Timestep e Networked Physics](https://gafferongames.com/)
- Rocket League GDC — “It IS Rocket Science! The Physics of Rocket League Detailed”
