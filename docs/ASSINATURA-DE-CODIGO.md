# Assinatura de código (rascunho para a SignPath Foundation)

Status: **rascunho, ainda não enviado**. Este arquivo vira a página "Code signing policy" exigida pela SignPath Foundation quando o pedido for aceito. Até lá não é linkado no README.

## O que é

A SignPath Foundation dá de graça um certificado de assinatura de código para projetos de código aberto. O `.exe` sai assinado por "SignPath Foundation", o Windows deixa de mostrar "editor desconhecido" e os antivírus confiam mais (o alerta do Avast que os amigos viram tende a sumir com o tempo).

Pedido: https://signpath.org/ (botão Apply). Condições: https://signpath.org/terms

## Condições e como o CataCarniça fica

| Condição | Situação |
|---|---|
| Licença OSI, sem dual-licensing comercial | OK: MIT |
| Sem código proprietário | OK: só .NET e bibliotecas MIT (CommunityToolkit.Mvvm) |
| Já lançado e mantido; funções descritas na página de download | OK: repositório de versões com README |
| Binário gerado do código público, por build automático | OK: GitHub Actions no repositório público. Cada assinatura precisa de aprovação manual (o Dev aprova na SignPath) |
| MFA de todo o time no GitHub e na SignPath | Conferir no GitHub do Dev |
| Papéis definidos (autores, revisores, aprovadores) | Time de uma pessoa: Gustavo Dimas nos três |
| Não ser ferramenta de ataque | OK: detecta vírus; não explora falhas nem desliga proteções do Windows |
| Privacidade: o que sai do PC descrito numa política, mostrado na instalação, com opção de desligar | **Falta**: ver "A decidir" |
| Mudanças no sistema com aviso; desinstalação | OK: otimizações só no clique, com desfazer; desinstalador próprio |

## A decidir com o Dev antes de enviar

1. **Chave do VirusTotal embutida no .exe.** O CI injeta a chave (`VT_API_KEY`) no binário. Num .exe assinado pela fundação e com código aberto, qualquer um extrai a chave, e o binário deixa de ser reproduzível só com o código público. Saídas possíveis: cada pessoa usa a própria chave (o app já guarda uma com DPAPI); um intermediário pequeno que guarda a chave fora do .exe; ou tirar a confirmação pelo VirusTotal.
2. **Política de dados.** `POLITICA-DE-DADOS.md` está desatualizada (ainda fala de ClamAV e de VirusTotal só por pedido). Precisa listar o que sai hoje: hash para o VirusTotal, download das listas de vírus, procura de versão nova no GitHub, ping do teste de rede e busca de drivers no Windows Update. A instalação precisa mostrar isso e cada um precisa de opção para desligar.

## Texto da página (quando aceito)

> ## Code signing policy
>
> Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org)
>
> - Committers and reviewers: [Gustavo Dimas](https://github.com/gustadimas)
> - Approvers: [Gustavo Dimas](https://github.com/gustadimas)
>
> Signed files: `CataCarnica.exe` and `CataCarnica-Setup.exe`, built by GitHub Actions from https://github.com/gustadimas/catacarnica.
>
> Privacy: see [Política de dados](POLITICA-DE-DADOS.md). This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

(A última frase só vale se o item 2 for resolvido com tudo desligável; senão, a página aponta só para a política.)
