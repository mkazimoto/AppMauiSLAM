# SLAM 2D - Mapeamento e Localização Simultâneos (MAUI - Android)

Aplicativo .NET MAUI para Android que demonstra mapeamento 2D e localização de um robô com varreduras LIDAR sintéticas ou recebidas de um ESP32 via USB OTG. A interface, o protocolo serial e os algoritmos foram migrados do aplicativo Windows Forms `AppWinFormsSLAM`.

<img width="426" height="976" alt="scrcpy_gWkpKBdT2W" src="https://github.com/user-attachments/assets/3bcbe2e2-b999-423e-9b6b-4857b3c53842" />

<img width="1476" height="658" alt="Conexão dos dispositivos" src="https://github.com/user-attachments/assets/6aa7419b-c4a2-4b15-8478-c9f11de1ce5b" />

O projeto de firmware de referência do ESP32 com o LIDAR está em [xiaomi-lidar-lds01rr](https://github.com/mkazimoto/xiaomi-lidar-lds01rr).

## Requisitos

- SDK do .NET 10.
- Workload MAUI para Android (`dotnet workload install maui-android`).
- Android SDK 36.
- Dispositivo Android com suporte a USB Host (`android.hardware.usb.host`) e cabo/adaptador OTG para usar o ESP32.
- Para validação real do USB, um ESP32 com chip serial compatível (CDC ACM — incluindo o USB nativo dos ESP32-S2/S3/C3 —, CP210x, CH340/CH341, FTDI, Prolific ou STM32) e o LDS-01RR conectado ao firmware. Placas com dois conectores USB (como o ESP32-S3 DevKitC) devem usar a porta conectada ao chip serial (UART) ou a porta USB nativa, desde que o firmware habilite o USB Serial/JTAG; cabos somente de carga e adaptadores OTG sem suporte a dados não enumeram o dispositivo.

Não há suporte a Windows, iOS ou MacCatalyst nesta migração. O emulador Android serve para testar o simulador, mas não valida o USB Host físico.

## Compilar e executar

Na raiz do repositório:

```powershell
dotnet build .\src\LidarSlam.App\LidarSlam.App.csproj -f net10.0-android
```

O APK de depuração é gerado em `src\LidarSlam.App\bin\Debug\net10.0-android\com.mkazimoto.lidarslam-Signed.apk`.

Com um dispositivo Android conectado e depuração USB habilitada:

```powershell
dotnet build .\src\LidarSlam.App\LidarSlam.App.csproj -t:Run -f net10.0-android
```

Também é possível gerar um APK autônomo (com os assemblies embutidos, sem depender de Fast Deployment) e instalá-lo diretamente:

```powershell
dotnet build .\src\LidarSlam.App\LidarSlam.App.csproj -f net10.0-android -p:EmbedAssembliesIntoApk=true
adb install -r .\src\LidarSlam.App\bin\Debug\net10.0-android\com.mkazimoto.lidarslam-Signed.apk
```

## Testes

Testes unitários do núcleo, parser serial e controlador:

```powershell
dotnet test .\tests\LidarSlam.Tests\LidarSlam.Tests.csproj
```

Verificações de alinhamento inicial, localização, armazenamento, mapa, cobertura/limpeza e navegação autônoma:

```powershell
dotnet run -c Release --project .\verification\InitialAlignmentChecks.csproj
```

Sonda de desempenho do núcleo (tempo e alocação por operação; usar sempre em Release para comparar antes/depois):

```powershell
dotnet run -c Release --project .\verification\PerformanceProbe\PerformanceProbe.csproj
```

## Como usar

- **Iniciar / Pausar / Continuar**: inicia, pausa ou retoma a simulação. Após a conclusão, o botão fica desabilitado como **Concluído**.
- **Limpeza**: habilitado quando há um mapa concluído ou salvo carregado no simulador e o modo USB está desconectado. Ao tocar, planeja um percurso em faixas paralelas que cobre toda a área livre alcançável do mapa, ignorando os obstáculos temporários, priorizando concluir um cômodo inteiro antes de passar ao próximo cômodo, e retorna ao ponto de origem, e faz o robô percorrê-lo usando a localização contra o mapa salvo, sem alterar o mapa nem o arquivo salvo. Durante a execução, o botão vira **Parar limpeza** e **Iniciar/Pausar/Continuar** pausa e continua a limpeza. O trecho do percurso já percorrido pelo robô é exibido em vermelho e o restante em azul-claro; o percurso permanece visível no mapa até **Reiniciar** ou trocar de mapa.
- **Reiniciar**: apaga o mapa salvo do ambiente selecionado e reinicia a posição, a rota e o mapa.
- **Mapa**: escolhe um dos cinco ambientes internos. Ao trocar de ambiente, o mapa concluído salvo é restaurado, se existir; um mapeamento incompleto é descartado.
- **USB e baud**: lista os dispositivos USB compatíveis encontrados, atualiza a lista automaticamente ao conectar/desconectar o cabo (e manualmente pelo botão **Atualizar**) e permite selecionar `115200`, `230400`, `460800` ou `921600` baud.
- **Conectar ESP32 via USB**: solicita permissão de acesso ao USB, interrompe o simulador e adiciona cada varredura recebida ao mapa. O dispositivo e a velocidade usados são salvos. **Desconectar** retorna ao simulador e reinicia o mapa de demonstração.
- **Navegação autônoma**: com o ESP32 conectado, inicia a exploração por fronteiras e o retorno à origem. A navegação pausa quando a localização é perdida e para se o robô não responder ou não houver rota livre até a origem.
- **Comandos manuais**: **Frente**, **Girar para Esquerda**, **Girar para Direita** e **Voltar** enviam um passo discreto ao firmware. Ficam desabilitados durante a navegação autônoma.
- **Grupos de controles**: tocar no cabeçalho **SIMULAÇÃO** ou **ESP32** expande ou recolhe o grupo; expandir um grupo recolhe o outro. A tela abre com o grupo **SIMULAÇÃO** expandido e o grupo **ESP32** recolhido.
- **Legenda**: inicia recolhida e expande ou recolhe a lista de itens ao ser tocada no canto superior direito do mapa.
- **Zoom e toque**: os botões `+`/`−` alteram o zoom; arrastar com um dedo desloca o mapa; a pinça com dois dedos faz zoom ancorado no centro dos dedos.

Na visualização:

- **Preto**: paredes fixas confirmadas, desenhadas como linhas contínuas suavizadas a partir dos pontos do mapa; paredes ruidosas são ajustadas em segmentos retos para compensar a oscilação das leituras do ESP32, e pontos isolados continuam como pequenos pontos.
- **Laranja**: obstáculos temporários ainda não confirmados como paredes fixas; são removidos quando o local fica livre.
- **Cinza-claro**: áreas percorridas pelos feixes das varreduras já registradas.
- **Branco**: feixes da varredura LIDAR atual.
- **Verde**: posição estimada do robô, com contorno preto e seta vermelha indicando a orientação.
- **Vermelho**: seta indicando a orientação do robô e trecho do caminho de limpeza já percorrido.
- **Azul-claro**: caminho planejado para a limpeza, cobrindo as áreas livres e retornando à origem; o trecho percorrido passa a ser exibido em vermelho.

A barra inferior mostra a pose estimada, o número de varreduras, o tamanho do mapa, a qualidade da localização e o estado da entrada USB. A tela permanece ligada enquanto a simulação está em execução ou o ESP32 está conectado.

## Protocolo do ESP32 e do LIDAR

O aplicativo recebe uma amostra por linha no formato CSV `angulo_graus,distancia_mm` (ou `angulo_graus:distancia_mm`), terminada em `\n`. Exemplo: `0,850` representa um retorno a 850 mm no ângulo 0°. O ângulo deve estar entre 0° e 360°, medido no sentido anti-horário a partir da frente do sensor; a passagem entre os extremos fecha uma varredura. Distâncias menores ou iguais a zero e maiores que 6500 mm são ignoradas; linhas inválidas geram uma mensagem de protocolo. Espaços ao redor do separador e caracteres de controle vindos do USB/CDC (como NUL e CR solto) são ignorados, e a mensagem de protocolo mostra esses caracteres invisíveis de forma escapada (`\u0000`), com a linha limitada a 60 caracteres para caber na barra de status do celular.

Na mesma conexão, o aplicativo envia comandos de movimento, um por linha terminada em `\n`: `FRENTE`, `ESQUERDA`, `DIREITA` e `VOLTAR`. Recomenda-se um passo de translação em torno de 10 cm e um passo de giro em torno de 15° no firmware.

O firmware do ESP32 deve decodificar o sinal do LDS-01RR; o aplicativo recebe o CSV serial, não o protocolo elétrico/binário nativo do sensor. 

No modo USB, o mapeamento aguarda uma varredura com duas paredes perpendiculares próximas para definir os eixos do mapa e a pose inicial na origem. As regras de alinhamento inicial, localização, preservação do mapa quando a localização é perdida, células temporárias, remoção de obstáculos móveis e salvamento automático são as mesmas do aplicativo original. Como feixes próximos da parede são mais precisos que feixes distantes, uma medição feita mais perto corrige a posição de uma parede definida por feixes distantes, deslocando a célula para a posição mais precisa medida e mantendo a evidência acumulada; medições mais distantes depois disso apenas reforçam a posição corrigida.

O simulador usa as mesmas regras do modo USB, com ruído nas leituras proporcional à distância (retornos próximos são mais precisos) e ruído de odometria. O mapa usa células de 2,5 cm; células recém-observadas aparecem como obstáculos temporários e passam a paredes fixas após observações repetidas, e são removidas quando feixes posteriores mostram que o local ficou livre.

## Armazenamento

Os dados ficam na pasta privada do aplicativo no Android (`FileSystem.AppDataDirectory`):

- `maps/`: um arquivo JSON por ambiente concluído, contendo paredes fixas confirmadas, obstáculos temporários e histórico de feixes.
- `serial-settings.json`: último dispositivo USB selecionado e velocidade serial.

A migração usa armazenamento novo e não importa os arquivos do Windows Forms em `%LOCALAPPDATA%\LidarSlamDemo`. O formato JSON interno dos mapas foi preservado.

## Estrutura

- `src/LidarSlam.Core`: algoritmos de SLAM, localização, alinhamento inicial, navegação autônoma, armazenamento, parser serial, sessão ESP32, abstrações de transporte e controlador da sessão. Não depende de MAUI, Android ou WinForms.
- `src/LidarSlam.Core/WallMap.cs`: detecção centralizada de paredes, obstáculos temporários e espaço livre, compartilhada pela simulação e pelas varreduras recebidas do ESP32, incluindo a correção de paredes por feixes mais próximos.
- `src/LidarSlam.Core/WallLineBuilder.cs`: conversão dos pontos de parede em polilinhas contínuas e suavizadas para exibição, ajustando nuvens ruidosas em segmentos retos.
- `src/LidarSlam.Core/CoveragePathPlanner.cs`: planejamento do percurso de limpeza em faixas paralelas sobre a área livre do mapa salvo, ignorando os obstáculos temporários e concluindo um cômodo inteiro antes de seguir para o próximo.
- `src/LidarSlam.App`: aplicativo MAUI Android, interface, ViewModel, canvas SkiaSharp e implementação USB nativa.
- `src/LidarSlam.App/Platforms/Android`: enumeração/permissão USB, transporte serial, filtro de dispositivos e tela sempre ligada.
- `src/LidarSlam.App/Views/MapCanvasView.cs`: renderização do mapa, grid, paredes suavizadas, feixes, robô, legenda e gestos de toque.
- `tests/LidarSlam.Tests`: testes do parser, sessão serial, armazenamento, controlador e detecção de paredes/linhas.
- `verification`: verificações de regressão do SLAM e da navegação autônoma.

## Dependências

- [SkiaSharp.Views.Maui.Controls](https://github.com/mono/SkiaSharp): desenho do mapa.
- [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet): propriedades e comandos MVVM.
- [UsbSerialForAndroid](https://github.com/anotherlab/UsbSerialForAndroid) (MIT): drivers USB serial sobre a API USB Host do Android.

## Limitações desta migração

- Suporte somente Android; não há projeto Windows, iOS ou MacCatalyst.
- A navegação autônoma depende apenas do mapa e da pose estimados pelo LIDAR; não detecta obstáculos que o sensor não vê, como degraus ou objetos baixos.
- O aplicativo não decodifica diretamente o protocolo do LDS-01RR e não fornece odometria.
- Ao ir para segundo plano, timers, navegação e aplicação de varreduras são pausados; não há serviço em primeiro plano. O mapa em memória é preservado e o usuário retoma manualmente.
- A desconexão do cabo USB interrompe a navegação e reinicia o mapa de demonstração.
- No modo de limpeza, o percurso é planejado sobre o mapa salvo e não detecta obstáculos ausentes do mapa nem controla um aspirador real.
- O resultado não é adequado para controle de um robô real sem validação de segurança e de hardware.
