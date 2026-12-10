# AnimStanceLE

Escolhe, **dentro do jogo**, qual estilo de animacao (pack OAR/DAR) toca para cada tipo de arma, no Skyrim LE 1.9.32
(Themis + OAR/DAR + MCO). O menu e um painel do **KHA-OS**, no estilo do RunicWheel. Sem MCM e sem Papyrus.

**Versao 0.5.0** - painel de selecao (mouse, teclado e gamepad) e o **AnimStance Patcher**, que acrescenta qualquer
pack de animacao sem editar nada a mao. Estilos incluidos de fabrica: punhos (Padrao MCO / Unarmed Moveset / Brawler).

## Requisitos
Skyrim LE 1.9.32 + SKSE 1.7.3, **KHA-OS** (desenha o painel), Themis Animation Runtime LE, e os packs de animacao.
Instale este mod **por baixo** dos packs.

## Uso no jogo
1. Abra o menu do KHA-OS e escolha **AnimStance LE** (ou a tecla `Hotkey` do INI).
2. Clique num estilo, ou **Cima/Baixo + Enter**; **Esq/Dir** muda o tipo de arma; **Esc** fecha.
   Gamepad: D-pad, **A** aplica, **B** fecha, LB/RB mudam de arma.
3. O tipo de arma na mao direita aparece marcado **IN HAND**. O estado fica no save. Log: `Data/SKSE/Plugins/AnimStance.log`.

## Adicionar um pack de animacao (para qualquer pessoa)
1. Arraste a **pasta do mod do pack** (ex.: `mods\Brawler`) para cima de **`AnimStancePatcher.bat`** (mantem a janela aberta e mostra os erros).
2. Confirme o tipo de arma (ja vem detetado), escreva o nome do estilo e responda `y`.
3. No MO2, instale a pasta **`AnimStance Patches`** (criada ao lado do `.exe`) como um mod e ponha-a **abaixo** do pack.

Os dois estilos de fabrica (Unarmed Moveset e Brawler) ja vem prontos: nao precisa do patcher para eles.

A ferramenta le o pack como esta instalado e escreve copias ajustadas na pasta dela: **nunca altera o pack**, e se o autor
do pack atualizar, basta correr de novo. Cada estilo e um ficheiro pequeno em `AnimStance.d/*.ini`; ha 64 seletores
disponiveis no ESP, nao e preciso editar nem regenerar nada. Comandos (`scan`, `add`, `list`, `remove`) em `patcher/LEIA-ME.txt`.
Packs que ja suportam o AnimStance a mao (condicao `HasMagicEffect` + um fragmento) tambem funcionam.

## Como funciona
Cada estilo usa uma **habilidade seletora** do `AnimStanceLE.esp`. O plugin adiciona a do estilo escolhido e remove as
outras chamando `Actor::AddSpell`/`RemoveSpell` do jogo; a condicao que o patcher acrescenta ao pack (`HasMagicEffect` no
`config.json` do OAR, ou uma linha no `_conditions.txt` do DAR) so e verdadeira enquanto o seletor dele esta no jogador.
Depois de cada troca o plugin le o estado de volta e o painel mostra **Applied** ou **Could not confirm**.

## Compilar (GitHub)
Envie a pasta (incluindo `.github`), va a **Actions** > "Build AnimStanceLE" > **Run workflow**. O workflow roda todos os
testes, compila `AnimStance.dll` e `AnimStancePatcher.exe` (MinGW 32 bits), confere os exports e empacota
(`AnimStanceLE_v*.zip` = o mod, `AnimStancePatcher_v*.zip` = a ferramenta). Localmente: `sh plugin/build.sh` e `sh patcher/build.sh`.

## O que foi e o que nao foi verificado
Verificado fora do jogo: testes do nucleo (INI, fragmentos, plano de troca, layout, navegacao); a biblioteca de patch contra
os 10 `config.json` reais (remover e recolocar a condicao devolve o ficheiro **byte a byte**); testes ponta a ponta do patcher
e 400 casos de fuzz com formatos de JSON aleatorios validados por um parser real; o renderizador contra um dispositivo D3D9
de teste; enderecos e assinaturas do jogo por desassemblagem. Confirmado em jogo pelo autor: o painel, as trocas e a leitura
de volta. **Nao testado em jogo**: o patcher no Windows (compilado, mas so executado em Linux), packs DAR reais, e a leitura
dos fragmentos pelo plugin.
