# Criatura

Una criatura de píxeles que vive en tu escritorio mientras usas Claude Code. Camina, se esconde tras la barra de tareas y se asoma. Cuando Claude trabaja, sale y te muestra qué está haciendo.

*English below.*

## Qué hace

- **Se nota qué pasa sin mirar el chat.** Su antena es azul si Claude piensa, ámbar si trabaja, roja si necesita tu permiso y verde cuando termina.
- **Le cuentas ideas.** Haz clic en la pestaña del borde derecho, en la criatura o pulsa `Ctrl + Alt + C`. Si Claude está trabajando, recibe la idea a mitad de tarea. Si está en pausa, la idea lo pone a trabajar.
- **Ves el código aparecer en VS Code.** Se abre el archivo que Claude acaba de modificar y una mini criatura recorre las líneas nuevas. Si las escribió uno de sus amigos, aparece él.
- **Sus amigos ayudan.** Si lo activas, los pedidos grandes se reparten entre varios ayudantes de Claude que trabajan a la vez. Cada uno aparece en pantalla con su tarea.
- **Se puede jugar con ella.** Acaríciala, lánzala, dale una galleta o explota sus pompas de jabón.
- **No estorba.** Se aparta con juegos y vídeos a pantalla completa, y no te cambia de archivo mientras escribes.

## Instalar

En Claude Code 2.1.275 o posterior:

```
/plugin install criatura --marketplace Kreyz22/criatura
```

1. Abre una conversación nueva de Claude Code: la criatura aparece sola.
2. Para conectarla con VS Code, escribe `/criatura:vscode` y recarga la ventana de VS Code. Repítelo cada vez que actualices el plugin, porque la extensión no se actualiza sola.

| Orden | Qué hace |
| - | - |
| `/criatura:llamar` | La despierta o la llama |
| `/criatura:ideas` | Muestra las ideas que guardaste para después |
| `/criatura:vscode` | Instala la extensión de VS Code incluida |
| `/criatura:dormir` | La cierra |

También puedes pedírselo a Claude con tus palabras: «despierta a la criatura», «¿qué ideas tengo guardadas?», «conecta la criatura con VS Code».

Con clic derecho sobre ella tienes más opciones: esconderla, abrir VS Code solo cuando Claude escriba o que no aparezca al empezar.

## Sus amigos

| Amigo | A qué se dedica |
| - | - |
| Lupa, la coneja azul | Busca y lee. No cambia nada |
| Tecla, la de los auriculares | Escribe código en los archivos que le tocan |
| Chispa, la del brote en la cabeza | Ejecuta pruebas y cuenta qué pasó |

Para que ayuden, abre el panel y marca **Repartir el trabajo con mis amigos**. Viene apagado. Desde ese momento, cuando un pedido tenga partes que no dependen entre sí, Claude las reparte entre varios subagentes que trabajan a la vez y al final junta el resultado. Lo pequeño lo sigue haciendo sola.

- **Es más rápido, pero gasta más.** Cada ayudante consume uso de tu plan por su cuenta.
- **Ves quién hace qué.** Llegan corriendo, reciben su encargo y trabajan al lado de la criatura. Un clic sobre un amigo te dice su tarea, y el panel los lista a todos.
- **No tienen permisos nuevos.** Si uno necesita tu permiso, la criatura te avisa con su nombre.

También puedes pedirlos por su nombre: «que Lupa busque dónde se valida el correo».

## Jugar con ella

- **Acaríciala** pasando el ratón de un lado a otro por encima: ronronea y salen corazones.
- **Arrástrala y lánzala.** Rebota en los bordes, y si la agitas mucho se marea.
- **Clic derecho, «Jugar con ella…»:** una galleta, pompas de jabón que se explotan con un clic, un baile o una visita de sus amigos.

En los ratos tranquilos también bosteza, saluda, baila o mira pasar una mariposa.

## Requisitos

- Claude Code, que necesita un plan de pago de Claude (Pro, Max, Ultra, Team o Enterprise), una cuenta de Claude Console o un proveedor de nube compatible. El plan gratuito de Claude no lo incluye. Criatura es gratis.
- Windows 10 u 11 para la criatura del escritorio. En macOS y Linux funcionan la extensión de VS Code y las ideas guardadas, pero no la criatura flotante.
- Node.js 22.2 o posterior en el `PATH`.

## Qué ejecuta y qué guarda

El plugin no usa la red. Todo se queda en `~/.criatura`, en tu equipo; lo único que sale de ahí son las ideas que escribes, que pasan a tu conversación con Claude.

- **Hooks** (`scripts/hook.mjs`): en cada evento de Claude Code anotan en `~/.criatura/eventos.jsonl` el tipo de acción, la carpeta del proyecto, el archivo, la línea, la descripción corta que Claude da a un comando o a un encargo, y qué ayudante lo hizo. No guardan tu código, tus mensajes ni los comandos. El registro se vacía al pasar de 512 KB.
- **Entrega de ideas**: lo que escribes en el panel se guarda en `~/.criatura/ideas` y un hook se lo pasa a Claude como petición tuya. Cuando Claude termina, un proceso de Node queda a la espera para poder despertarlo.
- **Reparto del trabajo**: solo si lo activas, un hook le indica a Claude una vez por conversación que puede repartir los pedidos entre subagentes. Los tres amigos están definidos en `agents/`.
- **La criatura** (`app/`): `Criatura.ps1` compila los archivos `.cs` de esa carpeta con el compilador de Windows y los ejecuta. Usa `-ExecutionPolicy RemoteSigned` solo para ese proceso. Lee el título y la posición de la ventana de VS Code para posarse encima, y la posición del ratón para seguirlo con la mirada. No guarda nada de eso.
- **La extensión de VS Code** (`vscode/`): solo se instala si la pides. Lee los mismos eventos y abre los archivos que Claude modifica.

Para borrar todo: desinstala el plugin, quita la extensión "Criatura" de VS Code y elimina la carpeta `~/.criatura`.

Cómo está protegida, qué límites tiene y cómo comprobar que nadie cambió sus archivos: [SECURITY.md](https://github.com/Kreyz22/criatura/blob/main/SECURITY.md).

## Mejoras e ideas

Se aceptan mejoras, correcciones e ideas de funciones que debería tener. Escríbeme a **velazquezxd1@gmail.com**. Lo que envíes se incorpora bajo la misma licencia.

Hecho por [King Kreyz](https://github.com/Kreyz22). Licencia MIT. Es un proyecto independiente, sin relación con Anthropic.

---

## English

A pixel creature that lives on your desktop while you use Claude Code. It wanders, hides behind the taskbar and peeks out. When Claude works, it comes out and shows you what is going on.

- **Status at a glance.** Its antenna is blue while Claude thinks, amber while it works, red when it needs your permission and green when it is done.
- **Tell it ideas.** Click the tab on the right edge, click the creature, or press `Ctrl + Alt + C`. Claude gets the idea mid-task, or wakes up to work on it when idle.
- **Its friends help.** Turn on **Share the work with my friends** in the panel (off by default) and Claude splits big requests into independent parts for several subagents working at once. Lupa searches and reads, Tecla writes code, Chispa runs tests. Each one shows up on screen with its task. It is faster on big requests, but every helper uses your plan. They get no extra permissions.
- **Play with it.** Pet it by moving the mouse back and forth, throw it, or right-click and choose "Play…" for a cookie, bubbles to pop, a dance or a visit from its friends.
- **Watch the code appear in VS Code.** Run `/criatura:vscode` once. Files Claude edits open by themselves and a mini creature, or the friend who wrote them, walks the new lines. Run it again after updating the plugin, because the extension does not update by itself.

Install it with `/plugin install criatura --marketplace Kreyz22/criatura` and start a new conversation. You can also ask in plain words: "wake the creature", "show my saved ideas", "connect the creature to VS Code".

It needs Claude Code, which requires a paid Claude plan (Pro, Max, Ultra, Team or Enterprise), a Claude Console account or a supported cloud provider. The free Claude plan does not include it. Criatura itself is free. It also needs Node.js 22.2 or later. The floating creature needs Windows 10 or 11; on macOS and Linux only the VS Code extension and saved ideas work.

**What it runs and stores.** The plugin makes no network requests. Hooks write the action type, project folder, file, line, Claude's short description of a command or delegated task, and which helper did it to `~/.criatura`, never your code, messages or commands. Ideas you type are stored there and passed to your Claude conversation as your request by a hook; a Node process waits in the background after each turn so an idea can wake Claude. The creature is C# source compiled by Windows PowerShell with `-ExecutionPolicy RemoteSigned` for that process only. It reads the VS Code window's title and position to sit on it, and the mouse position to look at it. The VS Code extension is installed only when you ask. To delete everything, uninstall the plugin and the "Criatura" extension and remove `~/.criatura`.

**Improvements and ideas.** Improvements, fixes and feature ideas are welcome at **velazquezxd1@gmail.com**. MIT license, by [King Kreyz](https://github.com/Kreyz22). Independent project, not affiliated with Anthropic.
