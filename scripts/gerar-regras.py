import json, sys
def h(t): return " ".join(f"{b:02x}" for b in t.encode())
def s(i, t, nocase=True, wide=False, palavra=False):
    d={"id":i,"hex":h(t)}
    if nocase: d["nocase"]=True
    if wide: d["wide"]=True
    if palavra: d["palavra"]=True
    d["_texto"]=t  # removido abaixo; só para revisar
    return d
SCRIPTS=["script","ps1","psm1","vbs","js","jse","wsf","hta","bat","cmd","lnk-args","decodificado","vba"]
regras=[
 {"id":"CC.Teste.EICAR","descricao":"Arquivo de teste antivírus EICAR (não é malware: serve para testar se a detecção funciona)",
  "efeito":"deteccao","rotulo":"Teste EICAR","tamanho":{"min":68,"max":128},
  "prefixoHash":{"bytes":68,"sha256":"275a021bbfb6489e54d471899f7db9d1663fc695ec2fe2a2c4538aabf651fd0f"},"sufixoPermitido":"whitespace-eicar"},
 {"id":"CC.Script.PS.BaixaExecuta","descricao":"PowerShell que baixa texto da internet e o executa (IEX + download)",
  "efeito":"pontos","pontos":35,"familia":"download-exec","alvo":SCRIPTS+["texto"],"tamanho":{"max":2097152},
  "strings":[s("iex","iex",palavra=True),s("ie","invoke-expression"),s("d1","downloadstring"),s("d2","downloadfile"),s("d3","invoke-webrequest"),s("d4","net.webclient"),s("d5","iwr",palavra=True),s("d6","invoke-restmethod")],
  "condicao":{"tipo":"all","de":[{"tipo":"any","de":["iex","ie"]},{"tipo":"any","de":["d1","d2","d3","d4","d5","d6"]}]}},
 {"id":"CC.Script.PS.CargaMemoria","descricao":"Decodifica base64 e carrega/executa na memória",
  "efeito":"pontos","pontos":30,"familia":"carga-mem","alvo":SCRIPTS+["texto"],"tamanho":{"max":2097152},
  "strings":[s("b","frombase64string"),s("l","reflection.assembly]::load"),s("iex","iex",palavra=True),s("ie","invoke-expression")],
  "condicao":{"tipo":"all","de":["b",{"tipo":"any","de":["l","iex","ie"]}]}},
 {"id":"CC.Script.PS.Oculto","descricao":"PowerShell com janela oculta e política de execução contornada",
  "efeito":"pontos","pontos":15,"familia":"evasao","alvo":SCRIPTS,"tamanho":{"max":2097152},
  "strings":[s("w1","-w hidden"),s("w2","-windowstyle hidden"),s("w3","-win hidden"),s("n1","-nop",palavra=True),s("n2","-noprofile"),s("e1","-executionpolicy bypass"),s("e2","-ep bypass"),s("e3","-exec bypass")],
  "condicao":{"tipo":"all","de":[{"tipo":"any","de":["w1","w2","w3"]},{"tipo":"any","de":["n1","n2","e1","e2","e3"]}]}},
 {"id":"CC.Script.VBS.BaixaExecuta","descricao":"VBScript/JScript que baixa um arquivo, grava em disco e executa",
  "efeito":"pontos","pontos":35,"familia":"download-exec","alvo":["script","vbs","js","jse","wsf","hta","vba","decodificado"],"tamanho":{"max":2097152},
  "strings":[s("sh","wscript.shell"),s("run",".run"),s("x1","msxml2.xmlhttp"),s("x2","winhttp.winhttprequest"),s("x3","msxml2.serverxmlhttp"),s("st","adodb.stream"),s("sv","savetofile")],
  "condicao":{"tipo":"all","de":["sh","run",{"tipo":"any","de":["x1","x2","x3"]},"st","sv"]}},
 {"id":"CC.Script.BAT.BaixaExecuta","descricao":"Arquivo de lote que baixa conteúdo com ferramentas do Windows (certutil, bitsadmin, mshta, powershell)",
  "efeito":"pontos","pontos":30,"familia":"download-exec","alvo":["bat","cmd","lnk-args","decodificado"],"tamanho":{"max":2097152},
  "strings":[s("c1","certutil"),s("c2","-urlcache"),s("b1","bitsadmin"),s("b2","/transfer"),s("m1","mshta http"),s("m2","mshta.exe http"),s("p1","powershell"),s("h1","http://"),s("h2","https://")],
  "condicao":{"tipo":"any","de":[{"tipo":"all","de":["c1","c2"]},{"tipo":"all","de":["b1","b2"]},"m1","m2",{"tipo":"all","de":["p1",{"tipo":"any","de":["h1","h2"]}]}]}},
 {"id":"CC.Script.HTA.Shell","descricao":"Aplicativo HTA que cria um shell do Windows",
  "efeito":"pontos","pontos":25,"familia":"download-exec","alvo":["hta"],"tamanho":{"max":2097152},
  "strings":[s("sc","<script"),s("ax","activexobject"),s("sh","wscript.shell")],
  "condicao":{"tipo":"all","de":["sc","ax","sh"]}},
 {"id":"CC.Geral.ApagaRecuperacao","descricao":"Comandos que apagam cópias de sombra ou desligam a recuperação do Windows (comum em ransomware)",
  "efeito":"pontos","pontos":20,"familia":"sabotagem","alvo":["pe"]+SCRIPTS,
  "strings":[s("v1","vssadmin delete shadows",wide=True),s("v2","vssadmin.exe delete shadows",wide=True),s("w1","shadowcopy delete",wide=True),s("b1","recoveryenabled no",wide=True),s("b2","wbadmin delete catalog",wide=True)],
  "condicao":{"tipo":"any","de":["v1","v2","w1","b1","b2"]}},
 {"id":"CC.Geral.NotaResgate","descricao":"Frases típicas de nota de resgate dentro de um executável",
  "efeito":"pontos","pontos":15,"familia":"cifragem","alvo":["pe"],
  "strings":[s("n1","your files have been encrypted",wide=True),s("n2","all your files are encrypted",wide=True),s("n3","seus arquivos foram criptografados",wide=True),s("n4","decrypt your files",wide=True)],
  "condicao":{"tipo":"any","de":["n1","n2","n3","n4"]}},
 {"id":"CC.Macro.AutoExecShell","descricao":"Macro que roda sozinha ao abrir o documento e chama shell, download ou PowerShell",
  "efeito":"pontos","pontos":35,"familia":"macro-exec","alvo":["vba"],
  "strings":[s("a1","autoopen"),s("a2","auto_open"),s("a3","document_open"),s("a4","workbook_open"),s("a5","autoexec"),s("s1","shell",palavra=True),s("s2","wscript.shell"),s("s3","urldownloadtofile"),s("s4","powershell"),s("s5","createobject(\"msxml2")],
  "condicao":{"tipo":"all","de":[{"tipo":"any","de":["a1","a2","a3","a4","a5"]},{"tipo":"any","de":["s1","s2","s3","s4","s5"]}]}},
]
for r in regras:
    for x in r.get("strings",[]): x.pop("_texto")
doc={"formato":"cc-regras/1","versao":"2026.11.27.1","autor":"CataCarniça",
     "observacao":"Regras próprias derivadas das tabelas de docs/research/v2/V §6. Textos em hexadecimal para este arquivo não ser confundido com malware por outros antivírus.",
     "regras":regras}
json.dump(doc, open(sys.argv[1],"w",encoding="utf-8"), ensure_ascii=False, indent=1)
