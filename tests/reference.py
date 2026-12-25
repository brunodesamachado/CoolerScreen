"""Imprime pacotes de referência, para o compare_protocol.ps1."""
import sys
from datetime import datetime
from pathlib import Path

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).parent / "referencia"))
from smartmonitor_protocol import telemetry, widget_values

for when, values, bright, off in [
    (datetime(2026, 12, 23, 0, 30, 5), {1: 55, 3: 12, 10: 16384, 12: 50}, 100, 5),
    (datetime(2026, 12, 27, 23, 59, 59), {21: -5, 19: 32767}, 0, 30),  # domingo e negativo
    (datetime(2028, 2, 29, 12, 0, 0), {}, 40, 0),
]:
    print(telemetry(when, values, bright, off).hex())
print(widget_values({}).hex())
