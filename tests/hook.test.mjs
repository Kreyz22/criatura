// Pruebas del puente entre Claude Code y la criatura (scripts/hook.mjs). Lanzan el programa de verdad, con
// los mismos datos que le daría Claude Code, y miran qué anota y qué responde. Se ejecutan con: node --test
// "tests/*.test.mjs"
import assert from 'node:assert/strict';
import { spawn, spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { after, beforeEach, test } from 'node:test';
import { fileURLToPath } from 'node:url';

// El programa que se prueba y las carpetas temporales que se van creando.
const HOOK = fileURLToPath(new URL('../plugins/criatura/scripts/hook.mjs', import.meta.url));
const casas = [];
let casa;

// Cada prueba usa su propia carpeta de datos vacía, para no tocar la de la persona. Al final se borran
// todas.
beforeEach(() => {
  casa = fs.mkdtempSync(path.join(os.tmpdir(), 'criatura-'));
  casas.push(casa);
});
after(() => casas.forEach((c) => fs.rmSync(c, { recursive: true, force: true })));

// Datos que Claude Code manda en todos los eventos.
const base = { session_id: 'sesion-1', cwd: 'C:\\demo' };

// Lanza el puente con una entrada y recoge su código de salida y lo que escribe. Imita una conversación
// atendida por una persona y sin abrir la criatura; «env» permite cambiar eso en cada prueba.
function lanzar(entrada, args = [], env = {}) {
  const proceso = spawn(process.execPath, [HOOK, ...args], {
    env: { ...process.env, CLAUDE_CODE_REMOTE: '', CLAUDE_CODE_ENTRYPOINT: 'cli', CLAUDE_CODE_SESSION_ATTENDED: '1', CRIATURA_DIR: casa, CRIATURA_SIN_CUERPO: '1', ...env },
  });
  let salida = '';
  let error = '';
  proceso.stdout.on('data', (d) => { salida += d; });
  proceso.stderr.on('data', (d) => { error += d; });
  proceso.stdin.end(typeof entrada === 'string' ? entrada : JSON.stringify(entrada));
  const fin = new Promise((listo) => {
    proceso.on('close', (codigo) => listo({ codigo, salida, error }));
  });
  return { proceso, fin };
}
// Lo mismo, pero espera directamente al resultado.
const correr = (...args) => lanzar(...args).fin;

// Lee lo que el puente ha anotado en el registro, un objeto por línea.
const eventos = () => fs.readFileSync(path.join(casa, 'eventos.jsonl'), 'utf8')
  .trim().split('\n').map((l) => JSON.parse(l));

// Deja una idea pendiente, igual que hace el panel de la criatura al pulsar Enviar.
function dejarIdea(texto, para = 'sesion-1', id = '001') {
  const carpeta = path.join(casa, 'ideas', 'pendientes');
  fs.mkdirSync(carpeta, { recursive: true });
  fs.writeFileSync(path.join(carpeta, `${id}.json`), JSON.stringify({ id, texto, para, proyecto: 'C:\\demo', creada: 1 }));
}
// Nombres de los archivos que hay en una carpeta de ideas.
const enCarpeta = (nombre) => fs.readdirSync(path.join(casa, 'ideas', nombre));

// Con esto la criatura sabe a qué línea ir. Las líneas nuevas empiezan en la 12: las dos primeras del trozo
// no cambiaron.
test('anota la línea y la cantidad de líneas nuevas de una edición', async () => {
  await correr({
    ...base,
    hook_event_name: 'PostToolUse',
    tool_name: 'Edit',
    tool_input: { file_path: 'C:\\demo\\app.js' },
    tool_response: { structuredPatch: [{ newStart: 10, lines: [' a', ' b', '-viejo', '+uno', '+dos', ' c'] }] },
  });
  const [evento] = eventos();
  assert.equal(evento.e, 'hizo');
  assert.equal(evento.c, 'escribe');
  assert.equal(evento.f, 'C:\\demo\\app.js');
  assert.equal(evento.l, 12);
  assert.equal(evento.n, 2);
});

// Al crear un archivo no hay diferencias que mirar, así que se cuentan todas sus líneas.
test('un archivo nuevo empieza en la línea 1', async () => {
  await correr({
    ...base,
    hook_event_name: 'PostToolUse',
    tool_name: 'Write',
    tool_input: { file_path: 'C:\\demo\\nuevo.js', content: 'a\nb\nc' },
    tool_response: { type: 'create', structuredPatch: [] },
  });
  assert.deepEqual([eventos()[0].l, eventos()[0].n], [1, 3]);
});

// Privacidad: se manda un secreto por los cuatro sitios posibles y no debe aparecer en el registro. La
// descripción corta de un comando sí se guarda.
test('no guarda código, mensajes ni comandos', async () => {
  const secreto = 'CLAVE-SECRETA-123';
  await correr({ ...base, hook_event_name: 'UserPromptSubmit', prompt: secreto });
  await correr({ ...base, hook_event_name: 'PreToolUse', tool_name: 'Bash', tool_input: { command: `echo ${secreto}`, description: 'Saluda' } });
  await correr({ ...base, hook_event_name: 'PostToolUse', tool_name: 'Write', tool_input: { file_path: 'a.js', content: secreto }, tool_response: {} });
  await correr({ ...base, hook_event_name: 'Stop', last_assistant_message: secreto });
  assert.ok(!fs.readFileSync(path.join(casa, 'eventos.jsonl'), 'utf8').includes(secreto));
  assert.equal(eventos()[1].d, 'Saluda');
});

// La idea llega a Claude mientras trabaja, se archiva y no se repite en el siguiente evento.
test('entrega la idea a mitad de tarea y una sola vez', async () => {
  dejarIdea('Agrega modo oscuro');
  const entrada = { ...base, hook_event_name: 'PostToolUse', tool_name: 'Read', tool_input: {}, tool_response: {} };
  const primera = JSON.parse((await correr(entrada)).salida);
  assert.equal(primera.hookSpecificOutput.hookEventName, 'PostToolUse');
  assert.match(primera.hookSpecificOutput.additionalContext, /Agrega modo oscuro/);
  assert.equal((await correr(entrada)).salida, '');
  assert.deepEqual(enCarpeta('pendientes'), []);
  assert.deepEqual(enCarpeta('entregadas'), ['001.json']);
});

// Claude Code puede lanzar varios hooks a la vez. Seis compiten por las mismas ocho ideas, y cada una debe
// entregarla solo uno.
test('varios hooks a la vez no duplican ninguna idea', async () => {
  const ideas = Array.from({ length: 8 }, (_, i) => `Idea número ${i}.`);
  ideas.forEach((texto, i) => dejarIdea(texto, 'sesion-1', `00${i}`));
  const entrada = { ...base, hook_event_name: 'PostToolUse', tool_name: 'Read', tool_input: {}, tool_response: {} };
  const salidas = await Promise.all(Array.from({ length: 6 }, () => correr(entrada)));
  assert.deepEqual(ideas.map((texto) => salidas.filter((s) => s.salida.includes(texto)).length), ideas.map(() => 1));
  assert.deepEqual(enCarpeta('pendientes'), []);
  assert.equal(enCarpeta('entregadas').length, 8);
});

// Si otro hook ya reservó la idea pero se cortó antes de quitarla de pendientes, no se repite: solo se
// termina de quitar.
test('una idea ya reservada no se entrega otra vez', async () => {
  dejarIdea('Ya entregada');
  fs.mkdirSync(path.join(casa, 'ideas', 'entregadas'), { recursive: true });
  fs.copyFileSync(path.join(casa, 'ideas', 'pendientes', '001.json'), path.join(casa, 'ideas', 'entregadas', '001.json'));
  const { salida } = await correr({ ...base, hook_event_name: 'UserPromptSubmit' });
  assert.equal(salida, '');
  assert.deepEqual(enCarpeta('pendientes'), []);
});

// Cada idea va a la conversación elegida en el panel. Las demás no la tocan.
test('una idea para otra sesión no se entrega aquí', async () => {
  dejarIdea('Para otra', 'sesion-2');
  const { salida } = await correr({ ...base, hook_event_name: 'UserPromptSubmit' });
  assert.equal(salida, '');
  assert.equal(enCarpeta('pendientes').length, 1);
});

// Las ideas son para la conversación principal. De un ayudante solo se anota que ha trabajado.
test('los subagentes no se quedan con las ideas', async () => {
  dejarIdea('Para el principal');
  const { salida } = await correr({ ...base, agent_id: 'sub-1', hook_event_name: 'PostToolUse', tool_name: 'Read', tool_input: {} });
  assert.equal(salida, '');
  assert.equal(eventos()[0].a, 'sub-1');
});

// Si queda una idea al acabar el turno, Claude sigue con ella en lugar de parar.
test('al terminar, una idea pendiente hace que Claude siga', async () => {
  dejarIdea('Sigue con esto');
  const { salida } = await correr({ ...base, hook_event_name: 'Stop' });
  const respuesta = JSON.parse(salida);
  assert.equal(respuesta.decision, 'block');
  assert.match(respuesta.reason, /Sigue con esto/);
});

// Con Claude parado, un proceso espera en segundo plano. El código 2 es la señal con la que Claude Code lo
// despierta.
test('la espera despierta a Claude con código 2 cuando llega una idea', async () => {
  const espera = lanzar({ ...base, hook_event_name: 'Stop' }, ['esperar']);
  await new Promise((r) => setTimeout(r, 900));
  dejarIdea('Despierta');
  const { codigo, error } = await espera.fin;
  assert.equal(codigo, 2);
  assert.match(error, /Despierta/);
});

// Si la persona escribe antes de que llegue una idea, la espera sobra y debe terminar sin avisar.
test('la espera se retira cuando empieza otro turno', async () => {
  const espera = lanzar({ ...base, hook_event_name: 'Stop' }, ['esperar']);
  await new Promise((r) => setTimeout(r, 900));
  await correr({ ...base, hook_event_name: 'UserPromptSubmit' });
  assert.equal((await espera.fin).codigo, 0);
});

// Sin nadie delante, esperar dejaría colgado el programa que lanzó a Claude. El último caso es un «claude
// -p» lanzado desde otra conversación.
test('en "claude -p" no se queda esperando', async () => {
  for (const env of [{ CLAUDE_CODE_ENTRYPOINT: 'sdk-cli' }, { CLAUDE_CODE_ENTRYPOINT: 'sdk-py' }, { CLAUDE_CODE_ENTRYPOINT: '' },
    { CLAUDE_CODE_ENTRYPOINT: 'claude-desktop', CLAUDE_CODE_SESSION_ATTENDED: '0' }]) {
    const inicio = Date.now();
    assert.equal((await correr({ ...base, hook_event_name: 'Stop' }, ['esperar'], env)).codigo, 0);
    assert.ok(Date.now() - inicio < 1500);
  }
});

// Un dato mal formado nunca debe estorbar a Claude, y un identificador con «..» no puede servir para salir
// de la carpeta.
test('una entrada rota o un id raro no rompen nada', async () => {
  assert.equal((await correr('esto no es json')).codigo, 0);
  const { codigo } = await correr({ session_id: '../../fuera', cwd: 'x', hook_event_name: 'UserPromptSubmit' });
  assert.equal(codigo, 0);
  assert.equal(eventos()[0].s, '');
});

// En las sesiones de la nube no hay escritorio, así que no se escribe nada.
test('en la nube no hace nada', async () => {
  await correr({ ...base, hook_event_name: 'SessionStart' }, [], { CLAUDE_CODE_REMOTE: 'true' });
  assert.ok(!fs.existsSync(path.join(casa, 'eventos.jsonl')));
});

// Firma, comprueba que todo coincide, altera una huella y confirma que se detecta y se dice qué archivo es.
test('verificar la integridad pasa con lo firmado y detecta un cambio', async () => {
  const manifiesto = path.join(casa, 'integridad.json');
  const env = { CRIATURA_MANIFIESTO: manifiesto };
  await correr('', ['firmar'], env);
  assert.ok(fs.existsSync(manifiesto));
  assert.equal((await correr('', ['verificar'], env)).codigo, 0);

  // Aquí se falsea la huella del primer archivo de la lista.
  const m = JSON.parse(fs.readFileSync(manifiesto, 'utf8'));
  const archivo = Object.keys(m.archivos)[0];
  m.archivos[archivo] = 'x'.repeat(64);
  fs.writeFileSync(manifiesto, JSON.stringify(m));
  const roto = await correr('', ['verificar'], env);
  assert.equal(roto.codigo, 1);
  assert.ok(roto.salida.includes(archivo));
});

// Recuerda volver a firmar antes de publicar. También comprueba que descargar el proyecto en Windows, que
// cambia los saltos de línea, no se toma por una modificación.
test('la lista publicada coincide con los archivos, también con saltos de línea de Windows', async () => {
  assert.equal((await correr('', ['verificar'])).codigo, 0, 'falta ejecutar: node plugins/criatura/scripts/hook.mjs firmar');

  // En una copia, cambia solo los saltos de línea (debe pasar) y después añade texto (debe fallar).
  const copia = path.join(casa, 'plugin');
  fs.cpSync(path.join(path.dirname(HOOK), '..'), copia, { recursive: true });
  const datos = path.join(copia, 'app', 'Datos.cs');
  fs.writeFileSync(datos, fs.readFileSync(datos, 'utf8').replace(/\r?\n/g, '\r\n'));
  const verificar = () => spawnSync(process.execPath, [path.join(copia, 'scripts', 'hook.mjs'), 'verificar'], { env: { ...process.env, CRIATURA_DIR: casa } }).status;
  assert.equal(verificar(), 0);
  fs.appendFileSync(datos, '// cambio');
  assert.equal(verificar(), 1);
});

// Una idea se entrega con el aviso de pedir confirmación, se recorta si es enorme y se ignora si no contiene
// texto.
test('una idea no vale como permiso, y una mal escrita se ignora', async () => {
  dejarIdea('x'.repeat(50_000));
  dejarIdea({ raro: true }, 'sesion-1', '002');
  const { salida, codigo } = await correr({ ...base, hook_event_name: 'UserPromptSubmit' });
  assert.equal(codigo, 0);
  const texto = JSON.parse(salida).hookSpecificOutput.additionalContext;
  assert.match(texto, /pide confirmación en el chat/);
  assert.ok(texto.length < 21_000);
  assert.deepEqual(enCarpeta('pendientes'), ['002.json']);
});

// El aviso de archivos cambiados sale al abrir una conversación. Sin lista con la que comparar, no molesta.
test('SessionStart avisa si un archivo del plugin no coincide, y calla si no hay manifiesto', async () => {
  const manifiesto = path.join(casa, 'integridad.json');
  fs.writeFileSync(manifiesto, JSON.stringify({ archivos: { 'scripts/hook.mjs': 'x'.repeat(64) } }));
  const aviso = await correr({ ...base, hook_event_name: 'SessionStart' }, [], { CRIATURA_MANIFIESTO: manifiesto });
  assert.match(JSON.parse(aviso.salida).systemMessage, /no coinciden.*scripts\/hook\.mjs/);
  assert.ok(eventos().some((e) => e.e === 'integridad'));

  const limpio = await correr({ ...base, hook_event_name: 'SessionStart' }, [], { CRIATURA_MANIFIESTO: path.join(casa, 'no-existe.json') });
  assert.equal(limpio.salida, '');
});

// Ayudas para las pruebas del reparto: escribir la configuración y sacar el texto que recibiría Claude.
const configurar = (datos) => fs.writeFileSync(path.join(casa, 'config.json'), JSON.stringify(datos));
const contexto = (salida) => (salida ? JSON.parse(salida).hookSpecificOutput?.additionalContext ?? '' : '');

// Recorre la vida completa de un ayudante y comprueba lo que la criatura necesita para mostrarlo. Tampoco
// aquí se puede guardar el encargo completo.
test('sigue a cada ayudante: quién llega, qué se le encarga y cuándo vuelve', async () => {
  const secreto = 'CLAVE-SECRETA-123';
  const pedido = { description: 'Buscar los formularios', subagent_type: 'criatura:lupa', prompt: secreto };
  await correr({ ...base, hook_event_name: 'PreToolUse', tool_name: 'Agent', tool_input: pedido });
  await correr({ ...base, hook_event_name: 'SubagentStart', agent_id: 'ag1', agent_type: 'criatura:lupa' });
  await correr({ ...base, hook_event_name: 'PostToolUse', tool_name: 'Agent', tool_input: pedido, tool_response: { status: 'async_launched', agentId: 'ag1', prompt: secreto } });
  await correr({ ...base, hook_event_name: 'PreToolUse', agent_id: 'ag1', agent_type: 'criatura:lupa', tool_name: 'Read', tool_input: { file_path: 'C:\\demo\\a.js' } });
  await correr({ ...base, hook_event_name: 'SubagentStop', agent_id: 'ag1', agent_type: 'criatura:lupa', last_assistant_message: secreto });

  const [encarga, llega, lanzado, lee, vuelve] = eventos();
  assert.deepEqual([encarga.e, encarga.c, encarga.g, encarga.d, encarga.a], ['usa', 'agente', 'criatura:lupa', 'Buscar los formularios', undefined]);
  assert.deepEqual([llega.e, llega.a, llega.g], ['llega', 'ag1', 'criatura:lupa']);
  assert.deepEqual([lanzado.e, lanzado.de, lanzado.fin], ['hizo', 'ag1', undefined]);
  assert.deepEqual([lee.a, lee.c], ['ag1', 'lee']);
  assert.deepEqual([vuelve.e, vuelve.a], ['vuelve', 'ag1']);
  assert.ok(!fs.readFileSync(path.join(casa, 'eventos.jsonl'), 'utf8').includes(secreto));
});

// Un identificador con símbolos raros se sustituye por una huella. Tiene que ser siempre la misma, o no se
// sabría que es el mismo ayudante.
test('un id de ayudante raro se cambia por uno seguro y siempre igual', async () => {
  for (const evento of ['SubagentStart', 'SubagentStop']) await correr({ ...base, hook_event_name: evento, agent_id: '../fuera@equipo', agent_type: 'x' });
  const [a, b] = eventos();
  assert.match(a.a, /^[0-9a-f]{16}$/);
  assert.equal(a.a, b.a);
});

// Apagado no dice nada, encendido lo pide una sola vez por conversación y, al volver a apagarlo, avisa de
// que ya no reparta.
test('solo pide repartir el trabajo si la persona lo activó', async () => {
  const mensaje = { ...base, hook_event_name: 'UserPromptSubmit' };
  assert.equal((await correr({ ...base, hook_event_name: 'SessionStart' })).salida, '');
  assert.equal((await correr(mensaje)).salida, '');

  configurar({ repartir: true });
  const texto = contexto((await correr(mensaje)).salida);
  assert.match(texto, /subagentes/);
  assert.match(texto, /no autoriza nada nuevo/);
  assert.equal((await correr(mensaje)).salida, '', 'se dice una sola vez');

  configurar({ repartir: false });
  assert.match(contexto((await correr(mensaje)).salida), /apagó/);
  assert.equal((await correr(mensaje)).salida, '');
});

// Al empezar, Claude recibe la indicación completa; con cada idea, un recordatorio. Al cerrar la
// conversación se borran sus marcas.
test('al abrir una conversación ya sabe que puede repartir, y una idea también lo pide', async () => {
  configurar({ repartir: true });
  assert.match(contexto((await correr({ ...base, hook_event_name: 'SessionStart' })).salida), /criatura:lupa/);
  dejarIdea('Haz tres páginas');
  const texto = contexto((await correr({ ...base, hook_event_name: 'UserPromptSubmit' })).salida);
  assert.match(texto, /Haz tres páginas/);
  assert.match(texto, /subagentes/);
  assert.match(texto, /pide confirmación en el chat/);

  await correr({ ...base, hook_event_name: 'SessionEnd' });
  assert.deepEqual(enCarpeta('../sesiones'), []);
});

// Un ayudante no debe repartir a su vez, y sin una persona que lo haya activado no se pide.
test('no pide repartir a los subagentes ni a los programas sin persona', async () => {
  configurar({ repartir: true });
  assert.equal((await correr({ ...base, hook_event_name: 'SessionStart' }, [], { CLAUDE_CODE_ENTRYPOINT: 'sdk-cli' })).salida, '');
  assert.equal((await correr({ ...base, agent_id: 'ag1', hook_event_name: 'UserPromptSubmit' })).salida, '');
});

// Si se añade un archivo de código y se olvida incluirlo en la lista firmada, esta prueba falla y dice cuál
// es.
test('todos los archivos de código están en la lista de integridad', async () => {
  const raiz = path.join(path.dirname(HOOK), '..');
  const { archivos } = JSON.parse(fs.readFileSync(path.join(raiz, 'integridad.json'), 'utf8'));
  for (const carpeta of ['app', 'agents', 'scripts', 'hooks'])
    for (const nombre of fs.readdirSync(path.join(raiz, carpeta))) assert.ok(archivos[`${carpeta}/${nombre}`], `falta ${carpeta}/${nombre}`);
});
