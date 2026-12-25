# CoolerScreen

App para Windows que controla a tela redonda de 480x480 dos water coolers vendidos com o **SmartMonitorX28** (USB `1A86:8040`). Mostra os sensores do PC, tem editor de temas com arrasta e solta e inicia sozinho com o Windows.

*Windows app for the round 480x480 AIO cooler screens that ship with SmartMonitorX28. The interface and docs are in Brazilian Portuguese.*

![Editor de temas](docs/editor.png)

## O que faz

- **Painel** com uso, temperatura e clock da CPU e da GPU, RAM, disco e rede.
- **Editor** com arrasta e solta: sensores ao vivo, anéis e barras que enchem com o sensor, relógio, textos e imagens, com encaixe automático e desfazer.
- **Fundo** com cor, imagem, GIF ou um trecho de vídeo. Vídeos quadrados de 480x480, com 24 quadros por segundo e 5 a 10 segundos, são os que melhor se encaixam.
- **Troca automática** de tema quando um jogo abre ou quando a CPU ou a GPU esquenta.
- **Apaga a tela** ao desligar ou suspender o PC, e reconecta sozinho na volta.

![Temas](docs/temas.png)

## Requisitos

- Windows 10 (2004) ou mais novo, 64 bits.
- [Runtime do .NET 10 para desktop](https://dotnet.microsoft.com/download/dotnet/10.0), ou o SDK para compilar.
- [PawnIO](https://pawnio.eu/), o driver que permite ler a temperatura da CPU. Sem ele, o resto funciona.
- O SmartMonitorX28 fechado: a tela só aceita um programa por vez.

O app pede administrador, porque ler a temperatura da CPU exige isso.

## Compilar

Na raiz do repositório, com o CoolerScreen fechado:

```powershell
dotnet publish src/CoolerScreen -c Release -o app
```

Depois abra `app\CoolerScreen.exe` e ligue o início com o Windows em **Ajustes**. Ele cria uma tarefa agendada chamada `CoolerScreen`.

Temas, preferências e a cópia do tema original ficam em `Documentos\CoolerScreen`.

## Antes de usar

Este projeto é independente, feito por engenharia reversa, e não tem ligação com o fabricante. Enviar um tema grava a memória da tela, e isso é por sua conta e risco. O app nunca grava firmware, limita o tamanho dos temas e espera entre as trocas automáticas.

Foi testado em um PC só, com uma tela `1A86:8040`. Telas parecidas de outros fabricantes podem usar outro protocolo.

Se o SmartMonitorX28 estiver instalado, o app guarda uma cópia do tema dele na primeira execução, para você poder voltar.

## Opções de linha de comando

| Opção | O que faz |
|---|---|
| `--tray` | inicia só na bandeja |
| `--autostart on` ou `off` | liga ou desliga o início com o Windows |
| `--dump ARQUIVO` | grava todos os sensores lidos |
| `--export PASTA` | compila todos os temas salvos |
| `--selftest PASTA GIF VIDEO` | testa o editor, os fundos animados e a troca automática |
| `--shots PASTA VIDEO` | fotografa a interface |

## Testes

```powershell
.\tests\compare_protocol.ps1
```

Compara os pacotes do app com a implementação de referência em Python, byte a byte. Os temas gerados por `--export` e `--selftest` são conferidos com `python tests\check_themes.py PASTA`.

## Protocolo

O formato dos pacotes e do arquivo de tema está em [docs/PROTOCOLO.md](docs/PROTOCOLO.md).

## Créditos

- Sensores: [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (MPL-2.0), usado como pacote NuGet.
- Documentação consultada sobre o protocolo: [AIOScreen](https://github.com/rodopoulos1/AIOScreen), [OpenChroma](https://github.com/Dnowdd/OpenChroma) e [Isengard LCD](https://github.com/IgorBressan/Super-frame-isengard-lcd). Nenhum código deles foi copiado.

## Licença

[MIT](LICENSE)
