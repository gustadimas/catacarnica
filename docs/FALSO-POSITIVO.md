# Alerta falso de antivírus (Avast e outros)

Por que acontece: o `CataCarnica.exe` é novo, não tem assinatura digital e mexe em coisas que antivírus vigiam (processos, tarefas agendadas, registro, quarentena). Cada versão nova tem outro hash, então o alerta volta até o programa ganhar reputação. O que resolve de vez é a assinatura de código (ver `ASSINATURA-DE-CODIGO.md`); enquanto isso, mande cada versão como falso positivo.

Quem envia: o Dev, com o e-mail do projeto (não o pessoal). Os textos abaixo estão em inglês porque os formulários são lidos em inglês.

## 1. Avast, AVG, Avira e Norton (Gen Digital)

- Formulário de falso positivo (arquivo por arquivo): https://www.avast.com/false-positive-file-form.php
- Programa de lista branca para desenvolvedores (melhor a longo prazo: dá acesso a um FTP para mandar toda versão nova antes de publicar; vale para todas as marcas da Gen): https://www.avast.com/whitelist-program-application

Arquivos a mandar: `CataCarnica-Setup.exe` e `CataCarnica.exe` da versão publicada (do repositório de versões).

Texto:

```
Product: CataCarniça (Windows desktop app, C# .NET 10, WPF)
Version: 0.1.<N>
Files: CataCarnica-Setup.exe, CataCarnica.exe
SHA-256: <hash do .sha256 publicado junto>
Detection shown: <nome da detecção que o Avast mostrou>

CataCarniça is an open-source (MIT) Windows utility in Brazilian Portuguese: a local antivirus scanner, a game performance optimizer and a disk cleaner. Source code: https://github.com/gustadimas/catacarnica
Releases are built by GitHub Actions from that public repository and published at https://github.com/gustadimas/catacarnica-releases with SHA-256 files and an ECDSA signature.

Why it may look suspicious: it runs elevated, creates scheduled tasks (start with Windows and a Start menu shortcut that opens it without a UAC prompt), lists running processes, moves detected malware to its own quarantine folder (with a restore button), and changes power/registry settings only when the user clicks "Optimize" (every change has an undo).
It does not use kernel drivers, does not inject into other processes and does not touch anti-cheat software.

This is a false positive. Please review and whitelist. Contact: <e-mail do projeto>
```

## 2. Microsoft Defender (para quem usa o Defender)

- https://www.microsoft.com/en-us/wdsi/filesubmission → entrar com conta Microsoft → "Software developer" → produto "Microsoft Defender Antivirus (Windows 10/11)" → "Incorrectly detected as malware/malicious".
- Só vale se o Defender acusar. O Microsoft não tem lista branca prévia para desenvolvedores: é por arquivo, e a resposta pode levar dias.

Texto: o mesmo de cima, trocando "Detection shown" pelo nome que o Defender mostrou e a versão das definições (Segurança do Windows › Proteção contra vírus e ameaças › Atualizações).

## 3. Outros antivírus

O VirusTotal mantém a lista de contatos de falso positivo de cada fabricante: https://docs.virustotal.com/docs/false-positive-contacts — mande o link do relatório do VirusTotal do arquivo.
