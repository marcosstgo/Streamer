"""Imagen de prueba «grabada en S-Log3 / S-Gamut3.Cine» para el CI de Streamer Pro 4.

Copia propia de las fórmulas publicadas por Sony (Technical Summary for S-Gamut3.Cine/S-Log3 y S-Gamut3/S-Log3), sin
usar el código de la app: si la app y esto no cuadran, la prueba lo ve. Escribe un PPM de 1920x1080 (8 bits, RGB) con:
  - arriba (0..540): 7 barras de colores de una escena en Rec.709 lineal (rojo, verde, azul, amarillo, cian,
    magenta, piel), pasadas a S-Gamut3.Cine y a S-Log3;
  - abajo (540..1080): 8 cartulinas grises de reflectancia 0, 2, 4.5, 9, 18, 36, 60 y 90 %.
Cada valor es el «nivel de video» (rango limitado: código 64 = 0, 940 = 1), que es lo que libobs entrega cuando lee el
video en rango limitado. FFmpeg lo convierte a YUV 4:4:4 en rango limitado BT.709 sin pérdida.

Uso: python video-slog3.py salida.ppm
"""
import math
import sys

W, H = 1920, 1080
BARS = [(0.40, 0.04, 0.04), (0.04, 0.40, 0.04), (0.04, 0.04, 0.40), (0.40, 0.40, 0.04),
        (0.04, 0.40, 0.40), (0.40, 0.04, 0.40), (0.35, 0.18, 0.12)]
GRAYS = [0.0, 0.02, 0.045, 0.09, 0.18, 0.36, 0.60, 0.90]


def slog3(x):
    """Reflectancia lineal -> código S-Log3 de 10 bits / 1023 (Sony)."""
    if x >= 0.01125000:
        return (420.0 + math.log10((x + 0.01) / (0.18 + 0.01)) * 261.5) / 1023.0
    return (x * (171.2102946929 - 95.0) / 0.01125000 + 95.0) / 1023.0


def npm(prim, white=(0.3127, 0.3290)):
    """Matriz RGB -> XYZ a partir de las primarias xy (SMPTE RP 177)."""
    def xyz(x, y):
        return [x / y, 1.0, (1 - x - y) / y]
    cols = [xyz(*p) for p in prim]
    m = [[cols[j][i] for j in range(3)] for i in range(3)]
    s = solve(m, xyz(*white))
    return [[m[i][j] * s[j] for j in range(3)] for i in range(3)]


def solve(a, b):
    """Gauss con pivote (3x3)."""
    m = [row[:] + [b[i]] for i, row in enumerate(a)]
    for c in range(3):
        p = max(range(c, 3), key=lambda r: abs(m[r][c]))
        m[c], m[p] = m[p], m[c]
        for r in range(3):
            if r != c:
                f = m[r][c] / m[c][c]
                m[r] = [m[r][k] - f * m[c][k] for k in range(4)]
    return [m[i][3] / m[i][i] for i in range(3)]


def inv(a):
    cols = [solve(a, [1.0 if i == j else 0.0 for i in range(3)]) for j in range(3)]
    return [[cols[j][i] for j in range(3)] for i in range(3)]


def mul(m, v):
    return [sum(m[i][k] * v[k] for k in range(3)) for i in range(3)]


def mat(a, b):
    return [[sum(a[i][k] * b[k][j] for k in range(3)) for j in range(3)] for i in range(3)]


REC709 = [(0.640, 0.330), (0.300, 0.600), (0.150, 0.060)]
SGAMUT3CINE = [(0.766, 0.275), (0.225, 0.800), (0.089, -0.087)]
TO_CAMERA = mat(inv(npm(SGAMUT3CINE)), npm(REC709))  # 709 lineal -> S-Gamut3.Cine lineal


def level(code):
    """Código de 10 bits / 1023 -> nivel de video (rango limitado)."""
    return (code * 1023.0 - 64.0) / 876.0


def to8(v):
    return max(0, min(255, int(round(v * 255.0))))


def pixel(rgb709):
    cam = mul(TO_CAMERA, list(rgb709))
    return bytes(to8(level(slog3(max(c, 0.0)))) for c in cam)


def main():
    out = sys.argv[1] if len(sys.argv) > 1 else "slog3.ppm"
    bars = [pixel(c) for c in BARS]
    grays = [pixel((g, g, g)) for g in GRAYS]
    top = b"".join(bars[min(6, x * 7 // W)] for x in range(W))
    bottom = b"".join(grays[min(7, x * 8 // W)] for x in range(W))
    with open(out, "wb") as f:
        f.write(b"P6\n%d %d\n255\n" % (W, H))
        f.write(top * (H // 2))
        f.write(bottom * (H - H // 2))
    for g, p in zip(GRAYS, grays):
        print(f"gris {g * 100:4.1f} %: S-Log3 nivel de video {p[0] / 255:.3f} ({p[0]})")
    for i, p in enumerate(bars):
        print(f"barra {i}: {p[0]},{p[1]},{p[2]}")


if __name__ == "__main__":
    main()
