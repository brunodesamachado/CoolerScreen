"""Protocolo da tela do SmartMonitorX28 (USB VID 1A86, PID 8040 ou 5722).

Só monta e interpreta bytes: nada aqui abre a porta serial.
"""
from __future__ import annotations

import struct
from dataclasses import dataclass
from datetime import datetime

BAUD = 1_000_000  # 8N1, sem controle de fluxo
USB_IDS = ((0x1A86, 0x5722), (0x1A86, 0x8040))  # ordem de busca do original
BLOCK = 4096
MAX_THEME = 4 * 1024 * 1024  # o original recusa temas maiores
ACK, NAK = 0x43, 0x15
GLYPHS = "0123456789.-"


def crc16(data: bytes) -> int:
    """CRC-16/MODBUS."""
    crc = 0xFFFF
    for byte in data:
        crc ^= byte
        for _ in range(8):
            crc = (crc >> 1) ^ 0xA001 if crc & 1 else crc >> 1
    return crc


def _seal(opcode: int, payload: bytes) -> bytes:
    body = struct.pack(">BH", opcode, len(payload) + 5) + payload
    return body + struct.pack(">H", crc16(body))


def telemetry(now: datetime, values: dict[int, int], brightness: int = 100,
              off_minutes: int = 5, channels: int = 21) -> bytes:
    """Pacote 0x66: relógio, brilho, tempo para apagar e valores por canal."""
    if not 0 <= brightness <= 100 or not 0 <= off_minutes <= 30:
        raise ValueError("brilho vai de 0 a 100 e off_minutes de 0 a 30")
    out = bytes([1, (now.year + 0x30) & 0xFF, now.month, now.day, now.hour,
                 now.minute, now.second, now.isoweekday() + off_minutes * 8,
                 brightness])
    for ch in range(1, channels + 1):
        out += struct.pack(">Bh", ch, int(values.get(ch, 0)))
    return _seal(0x66, out)


def widget_values(values: dict[int, int]) -> bytes:
    """Pacote 0x6E: valores por id de widget (o original manda até 20)."""
    if len(values) > 20:
        raise ValueError("no máximo 20 widgets")
    return _seal(0x6E, b"".join(struct.pack(">Bh", i, int(v)) for i, v in values.items()))


def upload_packets(blob: bytes, kind: str = "theme"):
    """Gera os pacotes de envio de um tema.

    A cada 256 blocos, e depois do "end", espere ACK antes de seguir.
    """
    if kind != "theme":
        raise ValueError("só temas: 'update' grava firmware e fica fora daqui")
    if len(blob) > MAX_THEME:
        raise ValueError("tema acima de 4 MB")
    tail = struct.pack(">IH", len(blob), crc16(blob))
    for i in range(0, len(blob), BLOCK):
        head = b"theme\0" + struct.pack(">H", i // BLOCK) + tail
        yield head.ljust(64, b"\0") + blob[i:i + BLOCK].ljust(BLOCK, b"\0")
    yield (b"end".ljust(8, b"\0") + tail).ljust(64, b"\0")


@dataclass
class Widget:
    kind: int  # 0x92 número, 0x93 imagem fixa, outros sem decodificação
    id: int
    channel: int
    x: int
    y: int
    w: int
    h: int
    raw: bytes


@dataclass
class Theme:
    direction: int
    width: int
    height: int
    total: int
    frames: list[bytes]
    widgets: list[Widget]


def parse_theme(blob: bytes) -> Theme:
    """Lê um img.dat."""
    if blob[0] != 0x96 or blob[0x40] != 0x81:
        raise ValueError("não parece um tema compilado")
    width, height = struct.unpack_from(">HH", blob, 0x47)
    pos, count = struct.unpack_from(">IH", blob, 0x4E)
    total, = struct.unpack_from(">I", blob, 0x58)
    widgets = []
    for off in range(0x80, BLOCK, 0x40):
        raw = blob[off:off + 0x40]
        if raw[0]:
            widgets.append(Widget(raw[0], raw[1], raw[2], *struct.unpack_from(">4H", raw, 3), raw))
    frames = []
    for _ in range(count):
        size, = struct.unpack_from(">I", blob, pos)
        frames.append(blob[pos + 4:pos + 4 + size])
        pos += 4 + size
    return Theme(blob[1], width, height, total, frames, widgets)
