# Seguridad de Criatura

*Security notes in Spanish. To report a problem, write to velazquezxd1@gmail.com.*

## Avisar de un problema

Escribe a **velazquezxd1@gmail.com** con los pasos para reproducirlo.

## Qué puede hacer en tu equipo

- Dibujar su ventana, la de sus amigos y su panel, y registrar el atajo `Ctrl + Alt + C`.
- Leer la posición del ratón y el título y la posición de la ventana de VS Code. No lo guarda.
- Abrir en VS Code los archivos que Claude modifica, y abrir una conversación nueva de Claude cuando lo pides en el panel.
- Pasarle a Claude lo que escribes en el panel.
- Indicarle a Claude que reparta el trabajo entre subagentes, solo si activas esa opción.
- Instalar su extensión de VS Code, solo si la pides.

No usa la red ni recoge estadísticas. Tampoco avisa a nadie si alguien modifica su copia.

## Cómo está protegida

| Punto | Protección |
| --- | --- |
| Abrir enlaces | Solo los esquemas `vscode:` y `claude-cli:`. Lo demás se ignora. |
| Abrir archivos en VS Code | Solo rutas locales absolutas, nunca rutas de red. Se pasan como argumentos, sin intérprete de órdenes. |
| Identificador de sesión | Solo letras, números, `-` y `_`, para que no sirva para salir de su carpeta. |
| Identificador de cada ayudante | La misma regla. Si trae otros símbolos, se sustituye por una huella. |
| Permisos de los ayudantes | Ninguno nuevo: usan los de tu conversación. Lupa solo tiene herramientas de lectura. A Tecla y a Chispa se les indica no publicar, no hacer commits y no borrar datos. |
| Textos que lee de `~/.criatura` | Se recortan y se les quitan los caracteres de control antes de mostrarlos. |
| Arranque de la ventana | Se lanza el PowerShell de Windows con la ruta fija del plugin. Ningún dato leído de `~/.criatura` entra en esa orden. |
| Ideas | Se entregan como petición tuya, pero con la indicación de que no valen como permiso: Claude debe confirmar en el chat antes de borrar, publicar, enviar, gastar, usar contraseñas o cambiar ajustes de seguridad. |

## Límites que conviene conocer

- **Un programa que ya se ejecute con tu cuenta de Windows puede escribir en `~/.criatura`**, y por tanto dejar una idea que Claude recibiría como tuya. La indicación anterior reduce el riesgo, pero no lo elimina: depende de que Claude la siga y de los permisos que le hayas dado.
- **Lo que se les indica a los ayudantes es una indicación, no un bloqueo.** Tecla y Chispa pueden usar la terminal; lo que de verdad las limita son los permisos que le hayas dado a Claude.
- **Ese mismo programa podría activar el reparto** en `~/.criatura/config.json`. Solo conseguiría que Claude use más ayudantes y gaste más de tu plan.
- **Compilar deja un archivo por un momento.** El compilador de Windows escribe un `.dll` temporal en la carpeta de temporales, lo carga y lo borra. El plugin no incluye ni deja ningún ejecutable.
- **El aviso de cambios detecta, no impide.** Quien pueda cambiar los archivos también puede rehacer la lista con la que se comparan.

## Comprobar que nadie cambió los archivos

`integridad.json` guarda la huella SHA-256 de cada archivo de código. Al empezar una conversación, si alguno no coincide, aparece un aviso en Claude Code y la criatura te lo dice. Para comprobarlo a mano:

```
node "<carpeta del plugin>/scripts/hook.mjs" verificar
```

Si cambias el código a propósito, rehaz la lista con la misma orden y `firmar` en lugar de `verificar`.
