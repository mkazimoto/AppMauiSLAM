# Instruções para Copilot — MAUI Android (AppMauiSLAM)

## Projeto

- App .NET MAUI Android em `src/LidarSlam.App` (`net10.0-android`, `com.mkazimoto.lidarslam`).
- Núcleo SLAM independente de MAUI em `src/LidarSlam.Core`.
- Testes unitários em `tests/LidarSlam.Tests`; verificações e sonda de desempenho em `verification/`.
- Interface e mensagens do app estão em português; preserve o idioma e o comportamento existente.

## Compilar e executar no celular

### Desenvolvimento com Fast Deployment

Use Fast Deployment quando o celular estiver conectado e o objetivo for iterar rapidamente pela IDE/linha de comando (`dotnet build -t:Run`). O APK gerado nesse modo **não contém os assemblies .NET embutidos** e depende do diretório `.__override__` no aparelho.

```powershell
dotnet build .\src\LidarSlam.App\LidarSlam.App.csproj -t:Run -f net10.0-android
```

**Importante:** não instale manualmente via `adb install` um APK de Debug gerado em modo Fast Deployment. Ele falha ao abrir com erro do `monodroid` semelhante a:

```text
No assemblies found in '/data/user/0/com.mkazimoto.lidarslam/files/.__override__/arm64-v8a' ... Assuming this is part of Fast Deployment. Exiting...
```

### Upload/instalação no celular com assemblies embutidos

Para gerar um APK autônomo, instalável diretamente via `adb`, compile com `EmbedAssembliesIntoApk=true`:

```powershell
dotnet build .\src\LidarSlam.App\LidarSlam.App.csproj -f net10.0-android --no-restore -p:EmbedAssembliesIntoApk=true
```

Depois instale e abra o app no aparelho conectado:

```powershell
$adb = "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe"
& $adb devices -l
& $adb install -r .\src\LidarSlam.App\bin\Debug\net10.0-android\com.mkazimoto.lidarslam-Signed.apk
$activity = (& $adb shell cmd package resolve-activity --brief com.mkazimoto.lidarslam | Select-Object -Last 1).Trim()
& $adb shell am start -n $activity
```

Verifique se o processo permanece ativo e se não houve crash:

```powershell
& $adb shell pidof com.mkazimoto.lidarslam
& $adb logcat -d -v time | Select-String -Pattern 'monodroid|FATAL|AndroidRuntime|Unhandled|Exception'
```

Observações:
- O APK standalone fica em `src\LidarSlam.App\bin\Debug\net10.0-android\com.mkazimoto.lidarslam-Signed.apk`.
- Use `-c Release` junto com `-p:EmbedAssembliesIntoApk=true` se precisar de um APK de Release autônomo.
- `adb` normalmente está em `%LOCALAPPDATA%\Android\Sdk\platform-tools\adb.exe`.
- Se o aparelho não aparecer em `adb devices`, verifique cabo/depuração USB/autorização do computador no celular.

## Validação

Antes de concluir alterações no núcleo, rode o menor conjunto relevante e depois as verificações:

```powershell
dotnet test .\tests\LidarSlam.Tests\LidarSlam.Tests.csproj
dotnet run -c Release --project .\verification\InitialAlignmentChecks.csproj
dotnet run -c Release --project .\verification\PerformanceProbe\PerformanceProbe.csproj
```

- Rode a sonda de desempenho sempre em `Release` e compare tempos/alocações antes/depois.
- Alterações no app MAUI devem compilar sem avisos:
  `dotnet build .\src\LidarSlam.App\LidarSlam.App.csproj -f net10.0-android --no-restore`
