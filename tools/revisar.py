"""Manda un cambio a Codex, DeepSeek y Gemini a la vez (errores y rendimiento) y junta lo que contesten.

    python tools/revisar.py --probar                      ¿contestan los tres?
    python tools/revisar.py --contexto "Qué cambia"       revisa la rama contra streamer-pro-4
    python tools/revisar.py --base HEAD~1                 solo el último commit

Solo ve lo que ya está en un commit. Los revisores leen un clon aparte: no pueden tocar el trabajo.
Las claves salen de las cuentas de cada CLI y de DEEPSEEK_API_KEY; aquí nunca se escriben ni se enseñan.
Sale con 0 si todos contestaron y leyeron el cambio completo; con 1 si alguno falló.
"""
import argparse, json, os, secrets, shutil, subprocess, sys, tempfile, time, urllib.error, urllib.request
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

CODEX = os.environ.get("REVISAR_CODEX", "gpt-6.2-sol")
DEEPSEEK = os.environ.get("REVISAR_DEEPSEEK", "deepseek-flash")
GEMINI = os.environ.get("REVISAR_GEMINI", "")  # vacío: el que escoja Gemini CLI
MAX_DIFF = 600_000  # caracteres; más grande, mejor por partes

PASADAS = {
    "errores": "Busca ERRORES reales: lógica, hilos, memoria nativa, estados que se quedan pegados, datos que se pierden, "
               "privacidad, y pruebas que pasan sin probar nada. No hables de rendimiento.",
    "rendimiento": "Mira SOLO el RENDIMIENTO, pensando también en computadoras modestas: trabajo por cuadro o por movimiento del "
                   "ratón, disco o esperas en el hilo de la interfaz, copias de video, asignaciones repetidas y arranque. "
                   "Di cada cuánto corre. No reportes lo despreciable.",
}


class Fallo(Exception):
    pass


def git(*a, cwd):
    p = subprocess.run(["git", *a], cwd=cwd, capture_output=True, encoding="utf-8", errors="replace")
    if p.returncode:
        raise Fallo(f"git {a[0]}: {p.stderr.strip()[:300]}")
    return p.stdout


def correr(cmd, texto, cwd, limite):
    exe = shutil.which(cmd[0])
    if not exe:
        raise Fallo(f"{cmd[0]} no está instalado")
    p = subprocess.Popen([exe, *cmd[1:]], cwd=cwd, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                         encoding="utf-8", errors="replace")
    try:
        out, err = p.communicate(texto, timeout=limite)
    except subprocess.TimeoutExpired:
        # Son .cmd: hay que cerrar también lo que abrieron.
        if os.name == "nt":
            subprocess.run(["taskkill", "/T", "/F", "/PID", str(p.pid)], capture_output=True)
        else:
            p.kill()
        p.communicate()
        raise Fallo(f"no contestó en {limite} s")
    if p.returncode or not out.strip():
        lineas = [x.strip() for x in err.splitlines() if x.strip()]
        motivo = [x for x in lineas if "error" in x.lower()] or lineas or ["sin respuesta"]
        raise Fallo(f"salida {p.returncode}: {motivo[-1][-400:]}")
    return out.strip()


def codex(texto, cwd, limite):
    return correr(["codex", "exec", "-m", CODEX, "-s", "read-only", "--skip-git-repo-check", "-"], texto, cwd, limite)


def gemini(texto, cwd, limite):
    modelo = ["-m", GEMINI] if GEMINI else []
    return correr(["gemini", *modelo, "--skip-trust", "--approval-mode", "plan", "-o", "text", "-p", "Haz lo que se pide arriba."],
                  texto, cwd, limite)


def deepseek(texto, cwd, limite):
    clave = os.environ.get("DEEPSEEK_API_KEY")
    if not clave:
        raise Fallo("falta DEEPSEEK_API_KEY en Windows")
    cuerpo = {"model": DEEPSEEK, "messages": [{"role": "user", "content": texto}], "max_tokens": 120000,
              "reasoning_effort": "low", "stream": False}
    q = urllib.request.Request("https://api.deepseek.com/chat/completions", json.dumps(cuerpo).encode(),
                               {"Content-Type": "application/json", "Authorization": "Bearer " + clave})
    try:
        with urllib.request.urlopen(q, timeout=limite) as r:
            c = json.load(r)["choices"][0]
    except urllib.error.HTTPError as e:
        raise Fallo(f"DeepSeek contestó {e.code}: {e.read().decode(errors='replace')[:300]}")
    except (OSError, KeyError, IndexError, ValueError) as e:
        raise Fallo(f"DeepSeek: {type(e).__name__}: {e}")
    if c.get("finish_reason") != "stop":
        raise Fallo(f"DeepSeek cortó la respuesta ({c.get('finish_reason')})")
    return (c["message"].get("content") or "").strip()


EQUIPO = {"codex": codex, "deepseek": deepseek, "gemini": gemini}


def pedir(quien, texto, sello, cwd, limite, prueba=False):
    """Hasta dos intentos. Vale solo si repite el sello, que va al final: así se sabe que le llegó todo."""
    inicio, error = time.time(), ""
    for _ in range(2):
        queda = limite - (time.time() - inicio)
        if queda < 20:
            break
        try:
            r = EQUIPO[quien](texto, cwd, int(queda))
            limpio = r.replace(sello, "").strip(" \n`:")
            if sello in r and (prueba or any(c.isalnum() for c in limpio)):
                return True, limpio, time.time() - inicio
            error = "solo repitió el sello, sin revisión" if sello in r else "contestó sin repetir el sello: no hay seguridad de que leyera todo el cambio\n\n" + r
        except Fallo as e:
            error = str(e)
    return False, error, time.time() - inicio


def main():
    for s in (sys.stdout, sys.stderr):
        s.reconfigure(encoding="utf-8", errors="replace")
    a = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    a.add_argument("--base", help="contra qué comparar (de fábrica, donde la rama salió de origin/streamer-pro-4)")
    a.add_argument("--contexto", default="", help="qué cambia y qué mirar con más cuidado")
    a.add_argument("--quien", default=",".join(EQUIPO), help="codex,deepseek,gemini")
    a.add_argument("--pasadas", default=",".join(PASADAS), help="errores,rendimiento")
    a.add_argument("--limite", type=int, default=540, help="segundos por revisor")
    a.add_argument("--salida", help="carpeta de los informes (de fábrica, una temporal)")
    a.add_argument("--referencia", help="carpeta con código oficial (p. ej. de OBS) para comparar; se les manda completo")
    a.add_argument("--biblioteca", help="carpeta grande (toda la documentación y el código de OBS): se copia en el clon para que Codex busque")
    a.add_argument("--probar", action="store_true", help="solo comprobar que contestan")
    o = a.parse_args()
    quienes, pasadas = o.quien.split(","), o.pasadas.split(",")
    if set(quienes) - set(EQUIPO) or set(pasadas) - set(PASADAS):
        a.error("nombre desconocido en --quien o --pasadas")

    try:
        raiz = git("rev-parse", "--show-toplevel", cwd=Path(__file__).parent).strip()
        salida = Path(o.salida or tempfile.mkdtemp(prefix="revisar-")).resolve()
        salida.mkdir(parents=True, exist_ok=True)
        if o.probar:
            trabajos = [(q, "prueba") for q in quienes]
            limite, clon, armar = min(o.limite, 120), str(salida), lambda _: "Contesta solo con el código que sigue."
        else:
            cabeza = git("rev-parse", "HEAD", cwd=raiz).strip()
            base = git("rev-parse", o.base, cwd=raiz).strip() if o.base else git("merge-base", "origin/streamer-pro-4", "HEAD", cwd=raiz).strip()
            diff = git("diff", f"{base}..{cabeza}", cwd=raiz)
            if not diff.strip():
                raise Fallo(f"no hay cambios entre {base[:7]} y {cabeza[:7]}: no hay nada que revisar")
            if len(diff) > MAX_DIFF:
                raise Fallo(f"el cambio es muy grande ({len(diff):,} caracteres): revísalo por partes con --base")
            if git("status", "--porcelain", cwd=raiz).strip():
                print("Ojo: hay cambios sin commit; esos no se revisan.")
            # Un clon normal: Codex no puede abrir un worktree, y así nadie toca el trabajo.
            clon = str(salida / "repo")
            git("clone", "-q", "--no-checkout", raiz, clon, cwd=raiz)
            git("checkout", "-q", "--detach", cabeza, cwd=clon)
            nota = Path(clon, "AGENTS.md")
            nota = nota.read_text(encoding="utf-8") if nota.exists() else ""
            print(f"{base[:7]}..{cabeza[:7]}: {diff.count(chr(10)):,} líneas de diff → {salida}")
            trabajos, limite = [(q, p) for p in pasadas for q in quienes], o.limite
            ref = ""
            if o.biblioteca:
                shutil.copytree(o.biblioteca, Path(clon, "_obs"))
                ref = ("\n\n# Biblioteca de OBS\nEn la carpeta _obs están la documentación completa (docs/sphinx) y el código de OBS. "
                       "Si puedes leer archivos, comprueba ahí cada afirmación sobre OBS antes de reportarla y cita archivo y línea.\n")
            if o.referencia:
                archivos = sorted(x for x in Path(o.referencia).rglob("*") if x.is_file())
                if not archivos:
                    raise Fallo(f"no hay archivos en {o.referencia}")
                ref += ("\n\n# Código oficial de referencia\nNo es parte del cambio: sirve para comprobar. Si dices que algo no "
                       "coincide con OBS, cita aquí el archivo y la función.\n") + "".join(
                    f"\n## {x.name}\n```\n{x.read_text(encoding='utf-8', errors='replace')}\n```\n" for x in archivos)
                print(f"Referencia: {len(archivos)} archivos, {len(ref):,} caracteres")

            def armar(p):
                return (f"{nota}\n\n# Tu tarea\nRevisa este cambio de Streamer Pro. No modifiques nada. {PASADAS[p]}\n"
                        "Máximo 8 hallazgos, los más graves primero. Si no hay nada importante, di OK.\n\n"
                        f"# Contexto\n{o.contexto or '(sin contexto)'}\n\n# El cambio completo\n```diff\n{diff}\n```{ref}")
    except Fallo as e:
        print(f"NO SE PUDO: {e}")
        return 1

    def uno(t):
        quien, pasada = t
        sello = "SELLO-" + secrets.token_hex(4)
        texto = armar(pasada) + f"\n\nEmpieza tu respuesta con esta línea, tal cual: {sello}\n"
        try:
            bien, r, seg = pedir(quien, texto, sello, clon, limite, o.probar)
        except Exception as e:  # un fallo de uno no tumba a los demás
            bien, r, seg = False, f"{type(e).__name__}: {e}", 0
        print(f"{'bien ' if bien else 'FALLÓ'} {quien:9} {pasada:12} {seg:4.0f} s{'' if bien else '  ' + r.splitlines()[0][:200]}", flush=True)
        return quien, pasada, bien, r

    with ThreadPoolExecutor(len(trabajos)) as ex:
        todo = list(ex.map(uno, trabajos))
    malos = [f"{q} ({p})" for q, p, bien, _ in todo if not bien]
    if not o.probar:
        informe = salida / "informe.md"
        informe.write_text("\n\n".join(f"# {q}: {p}{'' if bien else ' (FALLÓ)'}\n\n{r}" for q, p, bien, r in todo) + "\n", encoding="utf-8")
        print(f"Informe: {informe}")
    print(f"FALTÓ: {', '.join(malos)}" if malos else "Contestaron todos.")
    return 1 if malos else 0


if __name__ == "__main__":
    sys.exit(main())
