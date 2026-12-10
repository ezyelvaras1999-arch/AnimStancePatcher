# AnimStance Patcher — Marco 1 (Core DLL + CLI)

Núcleo em C# (.NET 8) sem dependências de Papyrus para aplicar seletores `HasMagicEffect` (OAR/DAR) e gerar planos/fragmentos `.ini` compatíveis com o contrato **AnimStance LE**.

## Estrutura do repositório

- `AnimStancePatcher.sln` — Solução principal
- `src/AnimStance.Core/` — Biblioteca (`AnimStance.Core.dll`) com edição de texto byte-preserving (`TextPatcher`), descoberta de pool do ESP (`SlotPool`) e analisador/planeador (`ModAnalyzer`).
- `src/AnimStance.Cli/` — Executável CLI (`AnimStance.Cli.exe`) com os subcomandos `patch-file` e `plan`.
- `.github/workflows/build.yml` — Workflow do GitHub Actions que compila a DLL e o EXE `win-x64`, valida contra o `run_golden.py` (se `contract_kit/` estiver na raiz do repo) e disponibiliza os artefactos para download na aba **Actions**.

## Como validar no GitHub Actions

1. Envie todos os ficheiros deste ZIP para o seu repositório GitHub.
2. (Opcional, para rodar o teste automático na nuvem) Extraia o conteúdo de `AnimStance_contract_kit_v1.zip` para uma pasta chamada `contract_kit/` na raiz do repositório (de modo que exista `contract_kit/run_golden.py`).
3. Abra a aba **Actions** no GitHub, entre na execução do workflow **Build & Golden Gate** e:
   - Confira o log do passo **Run Golden Gate**.
   - Baixe o artefacto **AnimStance-Core-and-Cli-win-x64** (contém `AnimStance.Core.dll` e `AnimStance.Cli.exe` prontos para Windows).
