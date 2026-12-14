# SONORA

Estúdio de voz para Windows: monitoração processada, correção de afinação monofônica e gravação local. Execute **dist/SONORA.exe**. O arquivo é portátil, inclui a biblioteca de áudio e não exige instalador, Python, Node ou conexão com a internet. Requer Windows 10/11 x64 e .NET Framework 4.8, presente neste computador.

## Primeira tomada

1. Conecte os fones. Em **Áudio**, confira o microfone, o canal de entrada e a saída. No G325, selecione as entradas e saídas LIGHTSPEED.
2. Clique em **Cantar com afinação**. Comece em escala cromática se o tom da música ainda for desconhecido. O volume do retorno é independente do volume gravado.
3. Ajuste o ganho no microfone/interface. Deixe os picos da voz aproximadamente entre −18 e −6 dBFS, evitando vermelho. Ganho digital não recupera uma entrada já distorcida.
4. Escolha um preset e, para correção de afinação, habilite o afinador e selecione o **tom e a escala da música**. Cromática aceita as 12 notas. Para efeito marcado, aumente a força e reduza o tempo de correção; para voz natural, use correção mais lenta e moderada.
5. Clique em gravar. Ao parar, são finalizados dois WAV mono PCM de **24 bits**, na taxa nativa do microfone: `_DRY.wav` (entrada original, antes do ganho digital e dos efeitos) e `_FX.wav` (voz processada). A pasta é escolhida na interface. Desligar a monitoração não interrompe nem silencia a gravação.

Grave alguns segundos de silêncio ao final para preservar a cauda do reverb/delay. O WAV processado inclui o atraso introduzido pela correção; os arquivos têm a mesma duração, mas não recebem alinhamento automático. Não há acompanhamento, edição multipista ou compensação de latência de uma DAW.

## Evitar voz duplicada e reduzir atraso

O SONORA envia somente o caminho processado à saída. Se ainda ouvir uma segunda voz seca ao silenciar o retorno do aplicativo, desative **Escutar este dispositivo** nas propriedades do microfone no Windows. Na interface de áudio, desligue **Direct Monitor**. No headset Logitech G325, o controle equivalente é **Sidetone** no G HUB. [Manual do G325](https://www.logitech.com/content/dam/support/g-audio/g325/g325-lightspeed-setup-guide-amr.pdf#page=23)

Use entrada e saída na mesma interface quando possível. A saída WASAPI exclusiva pode reduzir o atraso e ocupa a saída durante a sessão. Para ouvir acompanhamento de outro aplicativo na mesma saída, escolha o modo compartilhado. Se o driver recusar a inicialização em exclusivo, o SONORA tenta compartilhado e informa a troca. Aumente o buffer se ouvir estalos ou se o contador de interrupções continuar crescendo.

O driver pode negociar um buffer diferente do solicitado. A fila de monitoração, os pacotes de captura e a janela de afinação são partes do percurso do sinal. A janela se adapta à nota cantada e tende a ser menor para notas agudas. Medir o atraso físico completo exige um ensaio de loopback entre a saída e a entrada.

## Processamento

- Filtro passa-altas, noise gate, equalização de graves/presença/ar, compressor, saturação, delay e reverb.
- Correção de afinação própria: análise YIN simplificada e transposição da voz original por leitura interpolada em janelas sobrepostas. Funciona em **uma voz por vez**, com melhor resultado em canto sustentado e microfone limpo. Não utiliza serviço externo nem substitui um plugin comercial com preservação de formantes; mudanças fortes podem produzir textura e alterar o timbre. “AutoTune” na interface descreve a função de afinação automática, sem afiliação com Antares.
- Limitador de pico na saída processada. A monitoração tem volume próprio; ele não altera os WAV.
- Fila de monitoração limitada para evitar acúmulo contínuo de atraso. Interrupções de áudio aparecem no contador. Gravação em thread separada; se o disco não acompanhar, a tomada é encerrada e o trecho válido é finalizado, com mensagem de erro.
- Os efeitos são atualizados durante o uso. Trocar dispositivo, canal ou buffer exige parar e religar o áudio.

## Problemas comuns

- **Sem entrada:** confira o dispositivo, canal e permissões de microfone dos aplicativos de desktop no Windows. O programa não altera permissões ou níveis do sistema.
- **Sem retorno:** habilite a monitoração, confira o volume e a saída selecionada. A gravação funciona com monitoração desligada.
- **Falha no exclusivo:** outro aplicativo pode estar usando a saída, ou o formato pode não ser suportado. Volte ao compartilhado.
- **Correção errada:** confira tom/escala, reduza ruído e instrumentos vazando no microfone; teste a escala cromática.
- **Gravação longa:** WAV RIFF tem limite de 4 GB por arquivo; antes desse limite, a gravação é encerrada com aviso. Faça tomadas separadas.

## Compilar e verificar

Fontes em `src/`; interface WinForms, engine WASAPI e DSP separados. O compilador .NET Framework do Windows é suficiente:

```powershell
./build.ps1
./test.ps1
```

Dependência fixa: NAudio **1.10.0**, distribuição `net35` sem dependências transitivas, escolhida por compatibilidade com o compilador/runtime instalados. Para restaurar:

```powershell
New-Item -ItemType Directory -Path vendor -Force
Invoke-WebRequest 'https://api.nuget.org/v3-flatcontainer/naudio/1.10.0/naudio.1.10.0.nupkg' -OutFile vendor/naudio.1.10.0.zip
Get-FileHash vendor/naudio.1.10.0.zip -Algorithm SHA256
Expand-Archive vendor/naudio.1.10.0.zip vendor/naudio-1.10.0
```

SHA-256 esperado do pacote: `E4A80EED41DAD794695F9C114432DE4667D20BDFA80825AA94D159708CF29217`. Não distribua binários modificados sem rever os testes e os avisos de licença. Veja `THIRD-PARTY-NOTICES.md`.

Os testes automatizados usam sinais sintéticos: afinação, limites do DSP, conversão PCM, independência da monitoração e integridade dos WAV. Não medem qualidade percebida ou latência física; isso exige avaliação com a voz e o hardware de destino.

Referências técnicas: [Microsoft — áudio de baixa latência](https://learn.microsoft.com/en-us/windows-hardware/drivers/audio/low-latency-audio), [WASAPI exclusivo](https://learn.microsoft.com/en-us/windows/win32/coreaudio/exclusive-mode-streams) e [NAudio](https://github.com/naudio/NAudio).
