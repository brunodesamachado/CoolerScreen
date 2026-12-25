# Protocolo da tela

Tela redonda de 480x480, serial USB, VID `1A86` e PID `8040` (o programa do fabricante também procura `5722`).

Itens marcados com **[terceiros]** vêm de outros projetos e não foram conferidos aqui.

## Conexão

1.000.000 baud, 8N1, sem controle de fluxo. A porta aceita um programa por vez.

O PC não transmite vídeo. Ele grava um tema uma vez, e o firmware anima o fundo e desenha os números. Depois o PC só manda valores.

## Telemetria

Formato: `[opcode 1B][tamanho total 2B][dados][CRC 2B]`. Inteiros em big-endian, CRC-16/MODBUS. Os dois pacotes abaixo se alternam, meio segundo cada.

### `0x66`: relógio, brilho e canais (77 bytes)

| Offset | Campo |
|---|---|
| 3 | `01` |
| 4 a 9 | ano menos 2000, mês, dia, hora, minuto, segundo |
| 10 | dia da semana (1 = segunda) + minutos para apagar × 8 |
| 11 | brilho, 0 a 100 |
| 12 em diante | 21 × (canal 1B, valor 2B) |

| Canal | Valor | Canal | Valor | Canal | Valor |
|---|---|---|---|---|---|
| 1 | temperatura CPU | 8 | clock memória GPU | 15 | disco usado |
| 2 | clock CPU | 9 | uso memória GPU | 16 | disco livre |
| 3 | uso CPU | 10 | RAM usada | 17 | uso disco |
| 4 | fan CPU | 11 | RAM livre | 18 | upload |
| 5 | temperatura GPU | 12 | uso RAM | 19 | download |
| 6 | clock GPU | 13 | temperatura disco | 20 | volume |
| 7 | uso GPU | 14 | disco total | 21 | temperatura externa |

O tempo para apagar conta a partir do último pacote recebido. Para apagar a tela, mande `1` e pare de transmitir **[terceiros]**.

### `0x6E`: valores por widget

Até 20 pares (id 1B, valor 2B). Vazio fica `6E 00 05 1E D0`.

## Envio de tema

Blocos de 64 bytes de cabeçalho + 4096 de dados, com zeros no fim do último.

| Offset | Campo |
|---|---|
| 0 | `theme`, ou `end` para fechar (sem dados) |
| 6 | número do bloco, 2B |
| 8 | tamanho total, 4B |
| 12 | CRC do arquivo inteiro, 2B |

- A cada 256 blocos, e depois do `end`, a tela responde `C` (0x43), ou NAK (0x15) para pedir reenvio.
- No fim ela reinicia, e a porta some por alguns segundos.
- O limite é 4 MB: o programa do fabricante recusa temas maiores. Outro projeto relata que os números ao vivo somem acima de cerca de 2 MB **[terceiros]**; o fabricante não aplica esse limite, e ele não foi conferido nesta tela.
- Existe também um envio de firmware no mesmo canal. Ele fica fora deste projeto de propósito.

## Arquivo de tema

Os primeiros 4096 bytes são registros de 64 bytes. Depois vêm os quadros, cada um com o tamanho em 4B seguido do JPEG (baseline, 4:2:0), e por fim as fontes, a partir de uma posição par.

| Tipo | Conteúdo |
|---|---|
| `0x96` | byte 1: rotação |
| `0x81` | 0x07 largura, 0x09 altura, 0x0E início dos quadros (4B), 0x12 quantidade (2B), 0x14 tempo por quadro em ms (3B), 0x17 `01`, 0x18 tamanho total (4B) |
| `0x92` | número: 1 id, 2 canal, 3 a 10 x, y, largura, altura, 11 alinhamento, 12 cor RGB565, 15 `FF`, 16 offset da fonte (4B), 20 altura, 22 larguras de `0123456789.-` |
| `0x93` | imagem fixa: 1 id, 3 a 10 posição e tamanho, 11 offset (4B), 15 cor RGB |
| `0x8E` | relógio: 1 id, 2 `15`, 3 a 10 posição e tamanho, 11 alinhamento, 12 cor RGB, 15 offset da fonte (4B), 19 altura, 21 largura dos dígitos, 23 larguras de `.` `-` `/` espaço `:` `年` `月` `日` `时` `分` `秒`, 45 formato em ASCII |
| `0x95` | anel que enche: 1 id, 2 canal, 3 a 6 x, y, 7 e 9 raio, 11 offset do desenho (4B), 15 cor da parte vazia e 17 cor cheia, RGB565 |
| `0x8B` | barra que enche: 1 id, 2 canal, 3 a 10 posição e tamanho, 11 `01` para cores lisas ou `00` para imagens, 12 cor vazia, 14 cor cheia, 16 moldura, RGB565; 18 e 26 largura, altura e offset (4B) das imagens vazia e cheia |

Alinhamento: 0 esquerda, 1 centro, 2 direita. No formato do relógio, 1 a 6 são ano, mês, dia, hora, minuto e segundo, como em `4:5:6`.

Fontes e imagens usam 1 byte de opacidade por pixel, um caractere após o outro.

O desenho do anel é só o quarto inferior direito, raio × raio, com 1 byte de opacidade por pixel. O diâmetro é 2 × raio − 1 e a tela espelha o resto. Anel e barra foram lidos no programa do fabricante e ainda não foram conferidos na tela. O ponto de partida do anel (embaixo, sentido horário) e o enchimento da barra da esquerda para a direita são suposições.
