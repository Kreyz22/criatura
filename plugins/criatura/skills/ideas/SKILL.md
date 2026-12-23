---
description: Muestra las ideas que la persona dejó guardadas en la criatura del escritorio y trabaja en la que elija. Úsala cuando pregunte por sus ideas guardadas o pendientes. Lists the ideas saved in the desktop creature.
allowed-tools: Bash(node "${CLAUDE_PLUGIN_ROOT}/scripts/ideas.mjs" *)
---

Ideas que siguen pendientes:

!`node "${CLAUDE_PLUGIN_ROOT}/scripts/ideas.mjs" listar`

1. Si no hay ninguna, dilo en una frase y termina.
2. Muéstralas en una lista corta y pregunta por cuál empezar, salvo que la persona ya lo haya dicho.
3. Trabaja en la idea elegida como en cualquier otra petición suya.
4. Cuando esté terminada, márcala: `node "${CLAUDE_PLUGIN_ROOT}/scripts/ideas.mjs" hecha <id>`. El id es lo que aparece entre corchetes.
