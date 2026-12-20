#!/usr/bin/env python3
"""Revisor de PRs con DeepSeek (tercera opinión, junto a Codex y Copilot).

Solo LEE: baja el diff y archivos del PR por la API de GitHub, se los manda a DeepSeek y publica
(o actualiza) un único comentario en el PR. No ejecuta nada del código del PR.
Variables: DEEPSEEK_API_KEY, GH_TOKEN, REPO (dueño/repo), PR (número), FORZAR=1 para saltar el tope de tamaño.
Opcional: SOLO_MOSTRAR=1 imprime el comentario en vez de publicarlo.
"""
import json, os, re, sys, urllib.request, urllib.error

API_GH = "https://api.github.com"
API_DS = "https://api.deepseek.com/chat/completions"
MODELOS = ["deepseek-v4-pro", "deepseek-flash"]
MARCA = "<!-- revisor-deepseek -->"
MAX_LINEAS_DIFF = int(os.environ.get("MAX_LINEAS_DIFF", "4000"))   # más que esto: solo con /deepseek
MAX_CHARS_DIFF = 180_000                                             # ~45k tokens
MAX_CHARS_CONTEXTO = 60_000
MAX_CHARS_ARCHIVO = 25_000
MAX_SALIDA = 32000   # incluye el razonamiento del modelo (si es poco, la respuesta sale vacía)
PRIORIDAD = (".cs", ".xaml", ".yml", ".yaml", ".py", ".ps1", ".sh", ".md", ".json", ".csproj")

KEY = os.environ.get("DEEPSEEK_API_KEY", "")
GH = os.environ.get("GH_TOKEN", "")
REPO = os.environ["REPO"]
PR = os.environ["PR"]
FORZAR = os.environ.get("FORZAR") == "1"


def limpiar(texto: str) -> str:
    """Nunca dejar la llave en un log o comentario."""
    return texto.replace(KEY, "***") if KEY else texto


def gh(ruta, metodo="GET", datos=None, aceptar="application/vnd.github+json"):
    req = urllib.request.Request(API_GH + ruta, method=metodo,
                                 data=json.dumps(datos).encode() if datos is not None else None,
                                 headers={"Authorization": f"Bearer {GH}", "Accept": aceptar,
                                          "X-GitHub-Api-Version": "2022-11-28", "User-Agent": "revisor-deepseek"})
    with urllib.request.urlopen(req, timeout=60) as r:
        cuerpo = r.read()
    if aceptar.endswith("diff") or aceptar.endswith("raw"):
        return cuerpo.decode("utf-8", "replace")
    return json.loads(cuerpo) if cuerpo else None


def paginar(ruta):
    out, page = [], 1
    while True:
        lote = gh(f"{ruta}{'&' if '?' in ruta else '?'}per_page=100&page={page}")
        out += lote
        if len(lote) < 100:
            return out
        page += 1


def partir_diff(diff: str):
    """Divide el diff por archivo: [(ruta, texto)]."""
    partes = re.split(r"(?m)^(?=diff --git )", diff)
    res = []
    for p in partes:
        if not p.strip():
            continue
        m = re.match(r"diff --git a/(\S+) b/(\S+)", p)
        res.append((m.group(2) if m else "?", p))
    return res


def prioridad(ruta):
    for i, ext in enumerate(PRIORIDAD):
        if ruta.lower().endswith(ext):
            return i
    return len(PRIORIDAD)


def armar_diff(diff):
    archivos = sorted(partir_diff(diff), key=lambda x: (prioridad(x[0]), len(x[1])))
    dentro, fuera, total = [], [], 0
    for ruta, texto in archivos:
        if total + len(texto) <= MAX_CHARS_DIFF:
            dentro.append(texto); total += len(texto)
        else:
            fuera.append(ruta)
    return "".join(dentro), fuera


def preguntar(sistema, usuario):
    ultimo_error = None
    for modelo in MODELOS:
        cuerpo = {"model": modelo, "max_tokens": MAX_SALIDA, "temperature": 0.2, "stream": False,
                  "messages": [{"role": "system", "content": sistema}, {"role": "user", "content": usuario}]}
        req = urllib.request.Request(API_DS, data=json.dumps(cuerpo).encode(), method="POST",
                                     headers={"Authorization": f"Bearer {KEY}", "Content-Type": "application/json"})
        try:
            with urllib.request.urlopen(req, timeout=600) as r:
                d = json.loads(r.read())
            texto = (d["choices"][0]["message"].get("content") or "").strip()
            if texto:
                return modelo, texto, d.get("usage", {})
            ultimo_error = f"respuesta vacía (finish_reason={d['choices'][0].get('finish_reason')}, uso={d.get('usage')})"
        except urllib.error.HTTPError as e:
            ultimo_error = f"HTTP {e.code}: {limpiar(e.read().decode('utf-8', 'replace'))[:300]}"
        except Exception as e:  # red, tiempo de espera
            ultimo_error = limpiar(str(e))[:300]
        print(f"[revisor] {modelo} falló: {ultimo_error}", file=sys.stderr)
    raise SystemExit(f"DeepSeek no respondió: {ultimo_error}")


SISTEMA = """Eres un revisor de código senior para Streamer Pro 4, un programa de streaming para Windows
(C#/.NET, WPF, libobs de OBS Studio) hecho en Puerto Rico. Revisas un pull request y escribes SIEMPRE en español.

Busca solo problemas reales e importantes:
- errores de lógica y casos límite;
- concurrencia e hilos (UI de WPF vs. hilos de libobs, condiciones de carrera, bloqueos);
- recursos y memoria (objetos de libobs sin liberar, eventos sin desuscribir, archivos abiertos);
- seguridad (claves de stream o tokens en logs o en disco sin protección, rutas, ejecución de procesos, entradas externas);
- rendimiento: regla del proyecto: toda función nueva es opcional, viene apagada de fábrica y cuesta cero (CPU/GPU/memoria) si está apagada;
- si el PR trae un documento de algoritmo (por ejemplo docs/bitrate-dinamico.md), da tu opinión técnica del algoritmo:
  umbrales, oscilación, reacción tardía o exagerada, casos donde baja la calidad sin necesidad, y mejoras concretas.

No inventes: si no estás seguro de algo porque no ves el código completo, dilo como pregunta y bájale la severidad.
No hagas comentarios de estilo, nombres, formato ni gustos. No repitas lo que el PR ya hace bien.

Formato de respuesta (Markdown):
### Hallazgos
Para cada uno:
**[alta|media|baja] `archivo:línea` — título corto**
Por qué es un problema (concreto: qué entrada o situación lo provoca y qué pasa).
Arreglo sugerido.

Si no hay nada importante, escribe exactamente: «Sin hallazgos importantes.»
Si hay documento de algoritmo, añade al final:
### Opinión del algoritmo
"""


def main():
    if not KEY:
        raise SystemExit("Falta DEEPSEEK_API_KEY")
    pr = gh(f"/repos/{REPO}/pulls/{PR}")
    sha = pr["head"]["sha"]
    diff = gh(f"/repos/{REPO}/pulls/{PR}", aceptar="application/vnd.github.v3.diff")
    lineas = diff.count("\n")
    if lineas > MAX_LINEAS_DIFF and not FORZAR:
        print(f"[revisor] diff de {lineas} líneas > {MAX_LINEAS_DIFF}: se salta (pide «/deepseek» para forzar).")
        return

    cuerpo_diff, fuera = armar_diff(diff)

    # Contexto: archivos cambiados pequeños, completos, en la versión del PR (solo lectura).
    contexto, usado = [], 0
    archivos = sorted(paginar(f"/repos/{REPO}/pulls/{PR}/files"), key=lambda f: prioridad(f["filename"]))
    for f in archivos:
        if f.get("status") == "removed":
            continue
        try:
            txt = gh(f"/repos/{REPO}/contents/{urllib.request.quote(f['filename'])}?ref={sha}",
                     aceptar="application/vnd.github.raw")
        except urllib.error.HTTPError:
            continue
        if len(txt) > MAX_CHARS_ARCHIVO or usado + len(txt) > MAX_CHARS_CONTEXTO or "\x00" in txt:
            continue
        contexto.append(f"===== {f['filename']} (completo) =====\n{txt}")
        usado += len(txt)

    usuario = (f"PR #{PR}: {pr['title']}\nRama: {pr['head']['ref']} → {pr['base']['ref']}\n\n"
               f"Descripción del PR:\n{(pr.get('body') or '')[:6000]}\n\n"
               f"===== DIFF =====\n{cuerpo_diff}\n\n"
               + ("===== ARCHIVOS COMPLETOS PARA CONTEXTO =====\n" + "\n\n".join(contexto) if contexto else ""))

    modelo, texto, uso = preguntar(SISTEMA, usuario)
    ent, sal = uso.get("prompt_tokens", 0), uso.get("completion_tokens", 0)
    cache = uso.get("prompt_cache_hit_tokens", 0)
    # Precio aproximado (USD por millón de tokens); solo para tener idea del gasto.
    precio = {"deepseek-v4-pro": (0.55, 2.19), "deepseek-flash": (0.27, 1.10)}.get(modelo, (0.55, 2.19))
    costo = ((ent - cache) * precio[0] + cache * precio[0] / 4 + sal * precio[1]) / 1e6

    aviso = ""
    if fuera:
        aviso = "\n\n> Por tamaño quedaron fuera de la revisión: " + ", ".join(f"`{x}`" for x in fuera[:30])
    pie = (f"\n\n---\n<sub>Commit revisado `{sha[:10]}` · modelo `{modelo}` · {ent:,} tokens de entrada "
           f"({cache:,} en caché) / {sal:,} de salida · costo aprox. ${costo:.4f}. "
           "Es una opinión automática: Claude verifica cada hallazgo contra el código antes de cambiar nada. "
           "Para pedirla otra vez: comenta «/deepseek».</sub>")
    comentario = limpiar(f"{MARCA}\n## Revisión de DeepSeek\n\n{texto}{aviso}{pie}")

    if os.environ.get("SOLO_MOSTRAR") == "1":
        print(comentario)
        return
    existentes = [c for c in paginar(f"/repos/{REPO}/issues/{PR}/comments") if MARCA in (c.get("body") or "")]
    if existentes:
        gh(f"/repos/{REPO}/issues/comments/{existentes[-1]['id']}", "PATCH", {"body": comentario})
        print(f"[revisor] comentario actualizado ({existentes[-1]['html_url']})")
    else:
        c = gh(f"/repos/{REPO}/issues/{PR}/comments", "POST", {"body": comentario})
        print(f"[revisor] comentario publicado ({c['html_url']})")
    print(f"[revisor] modelo={modelo} entrada={ent} salida={sal} costo≈${costo:.4f}")


if __name__ == "__main__":
    main()
