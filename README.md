# AnimStance Patcher — Marco 1 (Core DLL + CLI)

Núcleo em C# (.NET 8) sem dependências de Papyrus para aplicar seletores `HasMagicEffect` (OAR/DAR) e gerar planos/fragmentos `.ini` compatíveis com o contrato **AnimStance LE**.

## Estrutura do repositório

- `AnimStancePatcher.sln` — Solução principal
- `src/AnimStance.Core/` — Biblioteca (`AnimStance.Core.dll`) com edição de texto byte-preserving (`TextPatcher`), descoberta de pool do ESP (`SlotPool`) e analisador/planeador (`ModAnalyzer`).
- `src/AnimStance.Cli/` — Executável CLI (`AnimStance.Cli.exe`) com os subcomandos `patch-file` e `plan`.
- `.github/workflows/build.yml` — Workflow do GitHub Actions que compila a DLL e o EXE `win-x64`, valida contra o `run_golden.py` (aceita `AnimStance_contract_kit_v1.zip` direto no repo) e disponibiliza os artefactos para download na aba **Actions**.
