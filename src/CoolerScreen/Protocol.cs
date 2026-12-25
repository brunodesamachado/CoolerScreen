using System;
using System.Collections.Generic;

namespace CoolerScreen
{
    /// <summary>
    /// Monta os pacotes da tela. Só bytes: não abre a porta.
    /// Mantido em C# 5 para poder ser testado sem SDK (tests/compare_protocol.ps1).
    /// </summary>
    public static class Protocol
    {
        public const int Baud = 1000000;
        public const int Channels = 21;

        /// <summary>CRC-16/MODBUS.</summary>
        public static ushort Crc16(byte[] data, int length)
        {
            int crc = 0xFFFF;
            for (int i = 0; i < length; i++)
            {
                crc ^= data[i];
                for (int bit = 0; bit < 8; bit++)
                    crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xA001 : crc >> 1;
            }
            return (ushort)crc;
        }

        /// <summary>Pacote 0x66: relógio, brilho, minutos para apagar e os 21 canais.</summary>
        public static byte[] Telemetry(DateTime now, IDictionary<int, int> values, int brightness, int offMinutes)
        {
            if (brightness < 0 || brightness > 100) throw new ArgumentOutOfRangeException("brightness");
            if (offMinutes < 0 || offMinutes > 30) throw new ArgumentOutOfRangeException("offMinutes");

            int weekday = now.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)now.DayOfWeek;
            var body = new List<byte>
            {
                1, (byte)(now.Year + 0x30), (byte)now.Month, (byte)now.Day,
                (byte)now.Hour, (byte)now.Minute, (byte)now.Second,
                (byte)(weekday + offMinutes * 8), (byte)brightness
            };
            for (int channel = 1; channel <= Channels; channel++)
            {
                int value;
                values.TryGetValue(channel, out value);
                value = Math.Max(short.MinValue, Math.Min(short.MaxValue, value));
                body.Add((byte)channel);
                body.Add((byte)(value >> 8));
                body.Add((byte)value);
            }
            return Seal(0x66, body);
        }

        /// <summary>Pacote 0x6E sem widgets extras, que o original intercala com o 0x66.</summary>
        public static byte[] EmptyWidgets()
        {
            return Seal(0x6E, new List<byte>());
        }

        private static byte[] Seal(byte opcode, List<byte> body)
        {
            int size = body.Count + 5;
            var packet = new byte[size];
            packet[0] = opcode;
            packet[1] = (byte)(size >> 8);
            packet[2] = (byte)size;
            body.CopyTo(packet, 3);
            ushort crc = Crc16(packet, size - 2);
            packet[size - 2] = (byte)(crc >> 8);
            packet[size - 1] = (byte)crc;
            return packet;
        }
    }
}
