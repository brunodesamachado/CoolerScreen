"""Confere os temas gerados por `CoolerScreen --export PASTA` ou `--selftest`, usando a referência em Python.

Uso: python check_themes.py PASTA_exportada
"""
import struct
import sys
from pathlib import Path

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).parent / "referencia"))
from smartmonitor_protocol import crc16, parse_theme, upload_packets

files = sorted(Path(sys.argv[1]).glob("*.dat"))
assert files, "nenhum tema exportado"
for file in files:
    blob = file.read_bytes()
    theme = parse_theme(blob)
    assert (theme.width, theme.height, theme.total) == (480, 480, len(blob))
    assert all(f[:2] == b"\xff\xd8" and f[-2:] == b"\xff\xd9" for f in theme.frames)
    frames_end = 4096 + sum(4 + len(f) for f in theme.frames)
    ends = [frames_end + frames_end % 2]
    for w in theme.widgets:
        assert w.x + w.w <= 480 and w.y + w.h <= 480 and w.w > 0 and w.h > 0
        if w.kind == 0x92:
            offset, height, *widths = struct.unpack_from(">IH12H", w.raw, 16)
            area = sum(widths) * height
        elif w.kind == 0x8B:
            assert w.raw[11] == 1 and not any(w.raw[18:])  # barra de cores lisas, sem imagem
            continue
        elif w.kind == 0x95:
            offset, = struct.unpack_from(">I", w.raw, 11)
            assert w.w == w.h and max(w.x, w.y) + 2 * w.w - 1 <= 480
            area = w.w * w.h
            mask = blob[offset:offset + area]
            assert mask[0] == 0 and mask[w.w - 1] > 200 and mask[-1] == 0, "quarto de anel errado"
        else:
            assert w.kind == 0x8E
            offset, height, digit, *rest = struct.unpack_from(">IHH11H", w.raw, 15)
            area = (digit * 10 + sum(rest)) * height
        assert offset >= ends[0] and offset + area <= len(blob)
        assert any(blob[offset:offset + area]), "fonte vazia"
        ends.append(offset + area)
    assert max(ends) == len(blob), "sobrou ou faltou dado no fim"
    assert file.with_suffix(".pkt").read_bytes() == b"".join(upload_packets(blob)), "pacotes diferem"
    print(f"OK {file.name}: {len(theme.frames)} quadro(s), {len(theme.widgets)} ao vivo, {len(blob)} bytes, crc {crc16(blob):04x}")
