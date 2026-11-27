# Frente F — Interface, empacotamento e CI (Fase 0)

Pesquisa feita em 26/11/2026. Legenda de evidência: **[DOC]** confirmado na documentação oficial ou no código-fonte oficial; **[TESTE]** reproduzido nesta sessão (SDK 10.0.404 em Linux, sem executar a UI); **[RELATO]** issue, post ou relato de terceiros; **[PENDENTE]** não confirmado, precisa de teste no Windows ou de leitura adicional.

## 1. Resumo de decisões

| # | Decisão | Evidência |
|---|---|---|
| D1 | **.NET 10 LTS** (`net10.0` no Core, `net10.0-windows` no App). Lançado em 11/11/2025, suporte até **14/11/2028**. Patch atual **10.0.15** (10/11/2026); SDKs **10.0.404** (banda 4xx) e 10.0.115 (banda 1xx). O .NET 11 (STS) saiu em 10/11/2026 e **não** será usado. O .NET 9 saiu de suporte em 10/11/2026. | [DOC] releases.json, página de política |
| D2 | `global.json` com `"version": "10.0.100"` e `"rollForward": "latestFeature"`. O `setup-dotnet` exige versão completa de SDK (curingas como `10.0.*` falham desde a v5.4.0) e com `latestFeature` instala o SDK mais alto da linha 10.0. | [DOC] README e releases do setup-dotnet |
| D3 | **Tema Fluent nativo do WPF** via `ThemeMode="System"` **no XAML** do `Application`. No XAML não gera o diagnóstico WPF0001; em C# gera **erro** WPF0001. Suprimir só com `#pragma` local, quando houver troca de tema em código. | [DOC] + [TESTE] |
| D4 | Cor azul-petróleo: **não há API pública** para trocar o accent no Fluent do WPF (o tema lê `SystemColors.AccentColor*Key`). Plano: dicionário próprio `Tema.Petroleo.xaml` que sobrescreve as chaves de pincel de accent (por exemplo `AccentButtonBackground`, `AccentFillColorDefaultBrush`) no `Application.Resources`. Exige o spike F-03. Se ficar frágil, usar o fallback descrito em D5. | [DOC] código-fonte + [PENDENTE] |
| D5 | WPF-UI (lepoco/wpfui **4.3.0**, MIT, 04/05/2026, inclui `net10.0-windows`) fica como **plano B**, não como padrão. Tem API de accent própria e NavigationView, mas adiciona dependência e um ciclo de releases de terceiros. | [DOC] NuGet + [RELATO] |
| D6 | **CommunityToolkit.Mvvm 8.4.2** (MIT, 25/03/2026), usando `[ObservableProperty]` e `[RelayCommand]` por source generator. Os ViewModels ficam no projeto Core (`net10.0`) para serem testados em Linux. | [DOC] |
| D7 | Testes: **xunit.v3 4.0.3** (Apache-2.0, 09/11/2026) no modo **Microsoft.Testing.Platform**, ativado por `global.json` (`"test": {"runner": "Microsoft.Testing.Platform"}`). Alternativa equivalente: MSTest 4.5.3 (MIT). | [DOC] + [PENDENTE] execução |
| D8 | Build do App WPF em Linux com `EnableWindowsTargeting=true`: **compila e publica** (`win-x64`, inclusive self-contained e ReadyToRun). A UI não roda em Linux. O CI oficial roda em Windows. | [TESTE] |
| D9 | Entrega **self-contained** `win-x64` com `SatelliteResourceLanguages=pt-BR`. Medido: 133 MB descompactado, **ZIP de cerca de 60 MB**. Framework-dependent ocupa 196 KB, mas exige o Desktop Runtime 10 instalado. `PublishSingleFile` fica adiado. Trimming é **bloqueado** pelo SDK (NETSDK1168). | [TESTE] |
| D10 | CI em `runs-on: windows-2025` (é o alvo de `windows-latest` hoje), com actions fixadas por **SHA completo**, `permissions: contents: read`, `concurrency`, `paths-ignore`, `restore --locked-mode`, ZIP e SHA-256 com `Get-FileHash`, e Dependabot para `github-actions` e `nuget`. | [DOC] |
| D11 | Central Package Management, `packages.lock.json` e **`RuntimeIdentifier=win-x64` declarado no csproj do App**. Sem isso, `--locked-mode` falha com NU1004 ao publicar com `-r`. | [TESTE] |
| D12 | Persistência em `%LocalAppData%\CataCarnica` com escrita atômica: arquivo temporário no mesmo diretório e depois `File.Move(tmp, destino, overwrite: true)`, ou `File.Replace` com backup. JSON via `System.Text.Json` com source generation. | [DOC] (atomicidade [PENDENTE]) |
| D13 | Manifesto com `<dpiAwareness>PerMonitorV2</dpiAwareness>`. O WPF apenas **lê** a awareness do processo e não a define. Sem manifesto, o app roda como system-aware. | [DOC] código-fonte + Learn |

## 2. Matriz de capacidades

| capacidade | candidato | Windows e arquitetura | permissão | dados enviados | licença ou termos | custo e quotas | falhas conhecidas | teste a executar | decisão |
|---|---|---|---|---|---|---|---|---|---|
| Runtime | .NET 10.0.15 LTS | Win10 1607+ e Win11 (x64, x86, Arm64). x64 emulado é suportado no Win11 Arm64 | usuário | nenhum (telemetria do CLI só no SDK; `DOTNET_CLI_TELEMETRY_OPTOUT=1` no CI) | MIT | grátis | — | rodar o ZIP em Win11 x64 limpo | **adotar** |
| Tema | Fluent nativo (`ThemeMode`) | Win10/11. Mica só no Win11 [PENDENTE] | usuário | nenhum | MIT (dotnet/wpf) | grátis | API experimental WPF0001. Estilos ainda sem paridade com o WinUI (#10393 aberta, todos os itens desmarcados). Crash em alto contraste no .NET 9 (#10043 fechada, contestada) [RELATO] | F-01 alto contraste; F-02 DataGrid/ListView com rolagem; F-03 accent | **adotar** |
| Tema (fallback) | WPF-UI 4.3.0 | `net10.0-windows7.0` | usuário | nenhum | MIT | grátis | dependência de terceiro; conflito de estilos se misturado ao Fluent nativo [RELATO] | só se F-03 falhar | **plano B** |
| MVVM | CommunityToolkit.Mvvm 8.4.2 | qualquer (netstandard2.0/net8.0) | — | nenhum | MIT | grátis | — | gerador em `net10.0` com C# 14 [PENDENTE] | **adotar** |
| MVVM manual | `INotifyPropertyChanged` próprio | qualquer | — | nenhum | — | — | boilerplate | — | rejeitar |
| Testes | xunit.v3 4.0.3 + MTP v2 | Linux (Core) e Windows (App) | — | nenhum | Apache-2.0 | grátis | 4.0 removeu o MTP v1; no SDK 10 o VSTest exige configuração [DOC] | `dotnet test` em Linux e no runner | **adotar** |
| Testes (alt.) | MSTest 4.5.3 / MSTest.Sdk | idem | — | nenhum | MIT | grátis | — | — | alternativa |
| Build em Linux | `EnableWindowsTargeting=true` | build sim, execução não | — | download dos targeting packs do NuGet | MIT | grátis | não executa XAML em runtime | — [TESTE ok] | usar só para dev/agente |
| Pacote | `publish` self-contained win-x64 | Win10/11 x64 | usuário, sem instalador | nenhum | MIT | cerca de 60 MB por artefato | exe sem assinatura: SmartScreen e Mark-of-the-Web [PENDENTE] | executar em VM sem runtime | **adotar** |
| Pacote (alt.) | framework-dependent | exige Desktop Runtime 10 | admin para instalar o runtime | — | — | 83 KB ZIP | erro de runtime ausente | — | rejeitar na Fase 0 |
| ReadyToRun | `PublishReadyToRun=true` | win-x64 | — | — | — | +0 MB medido (o framework já é R2R) | — | medir o tempo de inicialização no Windows | opcional; medir |
| Arquivo único | `PublishSingleFile` | — | — | — | — | — | extração de nativos do WPF [RELATO] | — | **adiar** |
| Trimming | `PublishTrimmed` | — | — | — | — | — | **NETSDK1168: não suportado com WPF** [TESTE] | — | **proibido** |
| CI | runner `windows-2025` | Server 2025 x64 | `contents: read` | código para a nuvem do GitHub | Termos do GitHub | Free/privado: minutos limitados, Windows com multiplicador [PENDENTE valores] | `-latest` migra de imagem; SDK pré-instalado 10.0.400 (imagem 20260830) | primeiro run | **adotar** |
| Checkout | actions/checkout v7.0.1 | — | `contents: read` | — | MIT | — | v7/v6.1 mudaram o default de `pull_request_target` | — | `3d3c42e5…` |
| SDK no CI | actions/setup-dotnet v6.1.0 | — | — | — | MIT | cache via `packages.lock.json` | validação estrita de `sdk.version` | — | `0f4a354d…` |
| Artefato | actions/upload-artifact v7.0.2 | — | — | ZIP para o storage de artefatos | MIT | quota de storage do plano [PENDENTE] | — | baixar e checar o hash | `cf430e03…` |
| Atualizações | Dependabot (actions e nuget) | — | PRs | metadados de dependências | GitHub | grátis | não gera alerta para action fixada por SHA [DOC] | — | **adotar** |
| Lock de actions | `gh actions-lock` (`.github/workflows/actions.lock`) | — | — | — | GitHub | — | GA em 28/10/2026 pelo changelog, mas a página de docs ainda diz "public preview" | — | avaliar na Fase 1 |
| Repo | `gh repo create … --private --source=. --remote=origin --push` | — | token gh | código | GitHub | grátis | — | `gh auth status` antes | **adotar** |
| Persistência | `%LocalAppData%\CataCarnica` + STJ source-gen | Win10/11 | usuário | nenhum | MIT | — | perfil roaming não sincroniza LocalAppData (desejado) | teste de queda no meio da escrita | **adotar** |
| DPI | manifesto PerMonitorV2 | Win10 1703+ | — | — | — | — | sem manifesto, imagem borrada em 125/150% [DOC] | 1024×768 a 125% e 150%; dois monitores | **adotar** |

## 3. Contratos e snippets

### 3.1 `global.json` (raiz)
```json
{
  "sdk": { "version": "10.0.100", "rollForward": "latestFeature", "allowPrerelease": false },
  "test": { "runner": "Microsoft.Testing.Platform" }
}
```
- `latestFeature` aceita qualquer 10.0.x ≥ 10.0.100 e escolhe o mais alto instalado: 10.0.404 na máquina local, 10.0.400 ou superior no runner. Não sobe para o 11. [DOC]
- A seção `test` liga o modo MTP do `dotnet test` no SDK 10. O MTP precisa ser ≥ 1.7. [DOC] Learn "Testing with dotnet test" (ms.date 2026-11-10)

### 3.2 `Directory.Build.props` (raiz)
```xml
<Project>
  <PropertyGroup>
    <LangVersion>latest</LangVersion>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <AnalysisLevel>latest-recommended</AnalysisLevel>
    <EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>
    <Deterministic>true</Deterministic>
    <ContinuousIntegrationBuild Condition="'$(GITHUB_ACTIONS)' == 'true'">true</ContinuousIntegrationBuild>
    <RestorePackagesWithLockFile>true</RestorePackagesWithLockFile>
    <NuGetAudit>true</NuGetAudit>
    <NuGetAuditMode>all</NuGetAuditMode>
    <SatelliteResourceLanguages>pt-BR</SatelliteResourceLanguages>
  </PropertyGroup>
</Project>
```
[TESTE] Com `TreatWarningsAsErrors` e `AnalysisLevel=latest-recommended`, o template WPF compila sem avisos. Com `TreatWarningsAsErrors`, os avisos de auditoria NuGet (NU1901–NU1904) viram erro de restore. Esse comportamento é desejado, mas pode quebrar o CI de surpresa quando sair um CVE.

### 3.3 `Directory.Packages.props`
```xml
<Project>
  <PropertyGroup><ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally></PropertyGroup>
  <ItemGroup>
    <PackageVersion Include="CommunityToolkit.Mvvm" Version="8.4.2" />
    <PackageVersion Include="xunit.v3" Version="4.0.3" />
  </ItemGroup>
</Project>
```

### 3.4 `src/CataCarnica.App/CataCarnica.App.csproj` (trecho)
```xml
<PropertyGroup>
  <OutputType>WinExe</OutputType>
  <TargetFramework>net10.0-windows</TargetFramework>
  <UseWPF>true</UseWPF>
  <RuntimeIdentifier>win-x64</RuntimeIdentifier>          <!-- obrigatório para o lock file + publish -r (NU1004) -->
  <EnableWindowsTargeting>true</EnableWindowsTargeting>  <!-- permite build em Linux; inócuo no Windows -->
  <ApplicationManifest>app.manifest</ApplicationManifest>
  <AssemblyName>CataCarnica</AssemblyName>
</PropertyGroup>
```
O projeto `CataCarnica.Core` fica em `net10.0`, sem `UseWPF`, e contém ViewModels, serviços puros e modelos. Os testes do Core rodam em Linux e no Windows.

### 3.5 `app.manifest` (DPI)
```xml
<assembly xmlns="urn:schemas-microsoft-com:asm.v1" manifestVersion="1.0">
  <application xmlns="urn:schemas-microsoft-com:asm.v3">
    <windowsSettings>
      <dpiAware xmlns="http://schemas.microsoft.com/SMI/2005/WindowsSettings">true/pm</dpiAware>
      <dpiAwareness xmlns="http://schemas.microsoft.com/SMI/2016/WindowsSettings">PerMonitorV2</dpiAwareness>
    </windowsSettings>
  </application>
  <compatibility xmlns="urn:schemas-microsoft-com:compatibility.v1">
    <application><supportedOS Id="{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}" /></application>
  </compatibility>
</assembly>
```
[DOC] Pelo Learn, apps WPF são system-aware por padrão. No `HwndTarget.cs` (dotnet/wpf, release/10.0), o WPF consulta `DpiUtil.GetProcessDpiAwareness` e não define a awareness. Como o .NET não usa `app.config`, o switch `DoNotScaleForDpiChanges` vai em `runtimeconfig` [RELATO, Q&A Learn]. [PENDENTE] Conferir no Gerenciador de Tarefas (coluna "Reconhecimento de DPI") que aparece "Por monitor (v2)".

### 3.6 `App.xaml` com Fluent e sobrescrita de accent
```xml
<Application x:Class="CataCarnica.App.App"
             xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             ThemeMode="System">                                   <!-- XAML: sem WPF0001 [TESTE] -->
  <Application.Resources>
    <ResourceDictionary>
      <ResourceDictionary.MergedDictionaries>
        <ResourceDictionary Source="Themes/Tema.Petroleo.xaml" />  <!-- spike F-03 -->
      </ResourceDictionary.MergedDictionaries>
    </ResourceDictionary>
  </Application.Resources>
</Application>
```
O que o código-fonte mostra (dotnet/wpf `PresentationFramework.Fluent/Resources/Theme/Light.xaml`):
- `<DynamicResource x:Key="SystemAccentColor" ResourceKey="{x:Static SystemColors.AccentColorKey}"/>` e as variantes Light1–3 e Dark1–3.
- Os pincéis são declarados como `AccentFillColorDefaultBrush = {StaticResource SystemAccentColorDark1}`.
- Os estilos usam `DynamicResource` em chaves intermediárias, como `AccentButtonBackground`, `AccentButtonForeground` e `AccentButtonBorderBrush` (`Styles/Button.xaml`).

Hipótese do F-03: chaves próprias do `Application.Resources` têm precedência sobre os dicionários mesclados que o `ThemeMode` injeta, então `Tema.Petroleo.xaml` redefine os pincéis de accent em versões claro e escuro. Paleta inicial: base `#0E6E73`, Light1 `#2A8C90`, Dark1 `#0A5458`, Dark2 `#073E41`. O contraste do texto branco sobre Dark1 deve atingir ≥ 4,5:1, a validar. Alternativa mais simples, também [PENDENTE]: definir `<Color x:Key="{x:Static SystemColors.AccentColorDark1Key}">` no app e verificar se a busca dinâmica pega o valor antes do recurso de sistema. A issue #9283 afirma que expor uma API pública de accent é um "next step" ainda não entregue [RELATO].

Troca de tema em código, quando houver um seletor Claro/Escuro/Sistema:
```csharp
#pragma warning disable WPF0001 // API experimental; isolada em ThemeService
Application.Current.ThemeMode = ThemeMode.Dark;
#pragma warning restore WPF0001
```

### 3.7 Acessibilidade (contrato de UI)
- Todo controle interativo sem texto visível (botões só com ícone, itens do menu lateral) recebe `AutomationProperties.Name` em pt-BR. Textos de ajuda usam `AutomationProperties.HelpText`.
- `FocusVisualStyle`: não remover (`{x:Null}` é proibido). O Fluent traz estilo de foco próprio. Testar a navegação por Tab, setas no menu lateral, Enter e Espaço, e atalhos `AccessText` com `_` em pt-BR (o .NET 10 corrigiu `RecognizesAccessKey` no Fluent [DOC]).
- Alto contraste: existe `Themes/Fluent.HC.xaml` no código, e os estilos usam `DataTrigger` em `SystemParameters.HighContrast` [DOC]. O .NET 10 lista "crashes relacionados a HighContrast corrigidos" [DOC]. Em alto contraste, desligar a sobrescrita de accent e não usar cor fixa.
- Tamanho mínimo: 1024×768 físicos a 150% dão cerca de **683×512 DIP** (a 125%, cerca de 819×614), menos a barra de tarefas. Regra: `MinWidth=640` e `MinHeight=480`. Abaixo de 900 DIP, o menu lateral vira compacto (só ícones com tooltip e nome de automação). Conteúdo sempre dentro de `ScrollViewer`.

### 3.8 Persistência
```csharp
var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CataCarnica");
Directory.CreateDirectory(dir);
var dest = Path.Combine(dir, "config.json");
var tmp  = dest + ".tmp";
await using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
    await JsonSerializer.SerializeAsync(fs, cfg, CataJsonContext.Default.Configuracao);
if (File.Exists(dest)) File.Replace(tmp, dest, dest + ".bak", ignoreMetadataErrors: true);
else File.Move(tmp, dest);

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(Configuracao))]
internal partial class CataJsonContext : JsonSerializerContext { }
```
[DOC] `File.Replace` exige que origem e destino estejam no mesmo volume, por isso o `.tmp` fica no mesmo diretório, e mantém backup opcional. A documentação **não garante atomicidade** [PENDENTE]. Na leitura, se o `config.json` estiver corrompido, tentar o `.bak` e, depois dele, os valores padrão.

### 3.9 Workflow `.github/workflows/ci.yml`
SHAs confirmados por `git ls-remote --tags` (tags leves, então o SHA é o commit) e pela página de releases, onde aparecem como "Latest", em 26/11/2026:

| action | tag | SHA do commit |
|---|---|---|
| actions/checkout | v7.0.1 | `3d3c42e5aac5ba805825da76410c181273ba90b1` |
| actions/setup-dotnet | v6.1.0 (03/11/2026) | `0f4a354dd5547a28c70b7853dbd95d5b67886e73` |
| actions/upload-artifact | v7.0.2 (07/10/2026) | `cf430e030ddbb5b0abf93d22962f4752f3646cd9` |

```yaml
name: ci
on:
  push:
    branches: [main]
    paths-ignore: ['docs/**', '**/*.md']
  pull_request:
    paths-ignore: ['docs/**', '**/*.md']
  workflow_dispatch:
permissions:
  contents: read
concurrency:
  group: ${{ github.workflow }}-${{ github.ref }}
  cancel-in-progress: true
env:
  DOTNET_NOLOGO: 'true'
  DOTNET_CLI_TELEMETRY_OPTOUT: 'true'
  NUGET_PACKAGES: ${{ github.workspace }}\.nuget\packages
jobs:
  build:
    runs-on: windows-2025
    timeout-minutes: 30
    defaults: { run: { shell: pwsh } }
    steps:
      - uses: actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1 # v7.0.1
        with: { persist-credentials: false }
      - uses: actions/setup-dotnet@0f4a354dd5547a28c70b7853dbd95d5b67886e73 # v6.1.0
        with:
          global-json-file: global.json
          cache: true
          cache-dependency-path: '**/packages.lock.json'
      - run: dotnet --info
      - run: dotnet restore --locked-mode
      - run: dotnet build -c Release --no-restore
      - run: dotnet test -c Release --no-build
      - name: Vulnerabilidades (falha se houver)
        run: |
          $out = dotnet list package --vulnerable --include-transitive 2>&1 | Out-String
          Write-Output $out
          if ($out -match 'has the following vulnerable packages') { exit 1 }
      - name: Publish self-contained
        run: dotnet publish src/CataCarnica.App -c Release -r win-x64 --self-contained -p:RestoreLockedMode=true -p:PublishReadyToRun=true -o out/CataCarnica
      - name: ZIP + SHA-256
        run: |
          $ver = "0.0.${{ github.run_number }}"
          $zip = "out/CataCarnica-$ver-win-x64.zip"
          Compress-Archive -Path out/CataCarnica/* -DestinationPath $zip
          $h = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
          "$h  $(Split-Path $zip -Leaf)" | Set-Content "$zip.sha256" -Encoding ascii
      - uses: actions/upload-artifact@cf430e030ddbb5b0abf93d22962f4752f3646cd9 # v7.0.2
        with:
          name: CataCarnica-win-x64
          path: out/*.zip*
          if-no-files-found: error
          retention-days: 14
```
Observações:
- [DOC] O cache do `setup-dotnet` exige `packages.lock.json`; sem ele, o step **falha**. O README alerta para NU1403 com `--locked-mode`, mitigável com `DisableImplicitNuGetFallbackFolder`.
- [PENDENTE] Na v7, o upload-artifact documenta "upload direto" (sem zipar de novo). Verificar se existe opção para evitar ZIP dentro de ZIP.
- O formato `.sha256` segue o do `sha256sum`. Para verificar no Windows: `(Get-FileHash x.zip).Hash`.

### 3.10 `.github/dependabot.yml`
```yaml
version: 2
updates:
  - package-ecosystem: github-actions
    directory: "/"
    schedule: { interval: weekly }
  - package-ecosystem: nuget
    directory: "/"
    schedule: { interval: weekly }
    groups:
      testes: { patterns: ["xunit*", "Microsoft.Testing.*"] }
```
[DOC] O Dependabot atualiza referências de actions, mas **não emite alertas de segurança** para actions fixadas por SHA. Por isso as atualizações semanais são o mecanismo de patch. `groups` vem da referência de opções [PENDENTE leitura]. Com `directory: "/"`, o ecossistema `nuget` lê o CPM da raiz [PENDENTE confirmar com o lock file].

### 3.11 GitHub CLI
```powershell
gh auth status                       # confirma conta e escopos (repo, workflow)
git init -b main; git add .; git commit -m "chore: fase 0"
gh repo create CataCarnica --private --source=. --remote=origin --push --description "Diagnóstico pessoal de PC"
```
[DOC] Sintaxe `gh repo create [<name>] --private --source <path> --remote <nome> --push`. O modo não interativo exige o nome e um flag de visibilidade.

## 4. Riscos transversais

1. **Fluent do WPF imaturo e experimental.** `ThemeMode` continua `[Experimental("WPF0001")]` na branch release/10.0 e na main (verificado no código em 26/11/2026). A issue #10393 (paridade com o WinUI) tem todos os itens abertos, inclusive DataGrid, ListView e ScrollViewer [RELATO]. Há relato de ListView dentro de TabControl redimensionando errado ao rolar (#9939) [RELATO]. *Mitigação:* `ThemeMode` só no XAML e encapsulado em um `ThemeService`. Smoke visual manual de cada tela em claro, escuro e alto contraste. WPF-UI como plano B.
2. **Accent personalizado sem API pública.** A sobrescrita por chaves internas pode quebrar em qualquer patch 10.0.x. *Mitigação:* spike F-03, teste de snapshot do dicionário de recursos (a lista de chaves esperadas existe no `Fluent.Light.xaml`) e fallback para o accent do sistema.
3. **Testes de UI no CI.** Os runners hospedados não garantem sessão interativa estável para automação de UI (FlaUI/UIA) [PENDENTE]. *Mitigação:* lógica em ViewModels testáveis no Core. No App, só testes STA mínimos, como carregar `App.xaml` e resolver recursos com `Dispatcher`. Testes visuais ficam manuais na Fase 0.
4. **Interop COM/WMI e STA.** A thread de UI do WPF é STA. Consultas WMI ou CIM longas na UI congelam a janela, e algumas APIs COM exigem STA, outras MTA. *Mitigação:* serviços de coleta assíncronos fora do dispatcher (`Task.Run` para MTA e thread STA dedicada quando a API pedir). Timeout e cancelamento em toda coleta.
5. **ARM64.** A entrega é só `win-x64`. Em Win11 Arm64 roda emulado (suportado [DOC]), mas leituras de hardware e drivers podem divergir. *Decisão:* declarar "x64 apenas" na Fase 0. `win-arm64` depende de teste real.
6. **Binário não assinado.** ZIP baixado recebe Mark-of-the-Web, e o SmartScreen pode bloquear um `.exe` sem assinatura [PENDENTE]. *Mitigação:* instruções de "Desbloquear" e verificação do SHA-256. Avaliar assinatura (por exemplo Azure Artifact Signing) depois.
7. **Deriva de SDK e runner.** `windows-latest` muda de imagem em 1–2 meses quando migra. A imagem documentada (20260830.247.1) traz o SDK 10.0.400, enquanto o local tem 10.0.404. *Mitigação:* label `windows-2025` fixo, `global.json` com `latestFeature`, `setup-dotnet` instalando o SDK e `dotnet --info` no log.
8. **Cadeia de suprimentos e tamanho do artefato.** Actions por SHA, `contents: read`, `persist-credentials: false`, sem `pull_request_target`, NuGet com lock e auditoria. O ZIP de cerca de 60 MB por run consome a quota de storage de artefatos, daí `retention-days: 14`. Os lockfiles de workflow (`actions.lock`) estão em GA desde 28/10/2026 pelo changelog e substituem o pin manual, mas ficam para a Fase 1.

## 5. Spikes pendentes (Windows real)

| id | teste | critério |
|---|---|---|
| F-01 | Ligar e desligar alto contraste com o app aberto (.NET 10.0.15) | sem crash; foco visível |
| F-02 | DataGrid e ListView com 5 mil linhas, rolagem e redimensionamento, nos temas claro e escuro | sem layout errático; rolagem fluida |
| F-03 | `Tema.Petroleo.xaml` sobrescrevendo os pincéis de accent; trocar o tema do sistema em execução | botões, checkboxes e progresso em azul-petróleo; contraste ≥ 4,5:1 |
| F-04 | 1024×768 a 125% e 150%; mover a janela entre monitores de DPI diferente | sem corte; texto nítido (PMv2) |
| F-05 | ZIP self-contained em VM Win11 sem .NET | abre; tempo de inicialização com e sem R2R |
| F-06 | `dotnet test` em modo MTP com xunit.v3 4.0.3 em Linux e no runner | verde nos dois |

## 6. Fontes (acessadas em 26/11/2026)

- .NET 10 release metadata: https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json (latest 10.0.15, SDK 10.0.404, lts, eol 2028-11-14); 11.0: https://builds.dotnet.microsoft.com/dotnet/release-metadata/11.0/releases.json
- Download do .NET 10: https://dotnet.microsoft.com/en-us/download/dotnet/10.0 (10.0.15, 10/11/2026, SDK 10.0.404/10.0.115)
- Política de suporte: https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core (STS de 24 meses; .NET 9 fim em 10/11/2026)
- SOs suportados: https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md
- WPF .NET 9 (Fluent, accent, WPF0001): https://learn.microsoft.com/dotnet/desktop/wpf/whats-new/net90 (ms.date 2026-02-10)
- WPF .NET 10: https://learn.microsoft.com/dotnet/desktop/wpf/whats-new/net100 (ms.date 2026-02-10)
- API: https://learn.microsoft.com/dotnet/api/system.windows.application.thememode ; https://learn.microsoft.com/dotnet/api/system.windows.window.thememode
- Código dotnet/wpf: branch `release/10.0` commit `680809acfe14` e `main` commit `df4df1d2a7ed` (26/11/2026): `ThemeMode.cs`, `Application.cs`, `HwndTarget.cs`, `PresentationFramework.Fluent/Resources/Theme/Light.xaml`, `Styles/Button.xaml`, `Themes/Fluent.HC.xaml`
- Issues [RELATO]: https://github.com/dotnet/wpf/issues/10393 ; https://github.com/dotnet/wpf/issues/10043 ; https://github.com/dotnet/wpf/issues/9939 ; https://github.com/dotnet/wpf/issues/9283 ; https://github.com/dotnet/wpf/issues/10044 (WindowsFormsHost + Fluent)
- DPI: https://learn.microsoft.com/en-us/windows/win32/hidpi/declaring-managed-apps-dpi-aware ; https://learn.microsoft.com/en-us/windows/win32/hidpi/setting-the-default-dpi-awareness-for-a-process
- NETSDK1100 / EnableWindowsTargeting: https://learn.microsoft.com/dotnet/core/tools/sdk-errors/netsdk1100
- dotnet test / MTP: https://learn.microsoft.com/dotnet/core/testing/unit-testing-with-dotnet-test (ms.date 2026-11-10)
- xUnit v3 4.0.0: https://xunit.net/releases/v3/4.0.0 (14/08/2026); lista: https://xunit.net/releases/
- NuGet (versões, licença, data): api.nuget.org para communitytoolkit.mvvm 8.4.2, xunit.v3 4.0.3, xunit.runner.visualstudio 4.0.1, mstest 4.5.3, microsoft.net.test.sdk 18.12.0, nunit 5.0.0, wpf-ui 4.3.0
- MVVM Toolkit generators: https://learn.microsoft.com/dotnet/communitytoolkit/mvvm/generators/overview
- File.Replace: https://learn.microsoft.com/dotnet/api/system.io.file.replace
- Runner images: https://github.com/actions/runner-images ; https://github.com/actions/runner-images/blob/main/images/windows/Windows2025-Readme.md (imagem 20260830.247.1)
- Releases: https://github.com/actions/checkout/releases ; https://github.com/actions/setup-dotnet/releases/tag/v6.1.0 ; https://github.com/actions/upload-artifact/releases ; README https://github.com/actions/setup-dotnet
- Segurança: https://docs.github.com/en/actions/reference/security/secure-use ; Dependabot: https://docs.github.com/en/code-security/dependabot/working-with-dependabot/keeping-your-actions-up-to-date-with-dependabot
- Lockfiles de workflow: https://github.blog/changelog/2026-10-28-github-actions-workflow-lockfiles-are-generally-available ; https://docs.github.com/en/actions/concepts/security/workflow-dependency-lockfiles
- gh: https://cli.github.com/manual/gh_repo_create
- Não abertos nesta sessão [PENDENTE]: docs de source generation do System.Text.Json, preços e quotas do GitHub Actions, referência de opções do Dependabot, docs do WPF-UI.

### Testes locais executados (SDK 10.0.404, Linux x64)
- `dotnet new wpf` + `EnableWindowsTargeting` → build OK. `ThemeMode="System"` no XAML → sem diagnóstico. `this.ThemeMode = …` em C# → **error WPF0001**.
- `publish -r win-x64`: FDD 196 KB (ZIP de 83 KB). Self-contained 141 MB (ZIP de 63,3 MB). Com `SatelliteResourceLanguages=pt-BR`, 133 MB (ZIP de 60,1 MB). R2R sem diferença de tamanho. `PublishTrimmed` → **NETSDK1168**.
- CPM + lock file: lock gerado sem RID e `restore -r win-x64 --locked-mode` → **NU1004**. Com `<RuntimeIdentifier>win-x64</RuntimeIdentifier>` no csproj → locked restore e publish self-contained OK.
