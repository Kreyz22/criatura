import assert from 'node:assert/strict';
import { spawn, spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { after, beforeEach, test } from 'node:test';
import { fileURLToPath } from 'node:url';

const HOOK = fileURLToPath(new URL('../plugins/criatura/scripts/hook.mjs', import.meta.url));
const casas = [];
let casa;

beforeEach(() => {
  casa = fs.mkdtempSync(path.join(os.tmpdir(), 'criatura-'));
  casas.push(casa);
});
after(() => casas.forEach((c) => fs.rmSync(c, { recursive: true, force: true })));

const base = { session_id: 'sesion-1', cwd: 'C:\\demo' };

function lanzar(entrada, args = [], env = {}) {
  const proceso = spawn(process.execPath, [HOOK, ...args], {
    env: { ...process.env, CLAUDE_CODE_REMOTE: '', CLAUDE_CODE_ENTRYPOINT: 'cli', CRIATURA_DIR: casa, CRIATURA_SIN_CUERPO: '1', ...env },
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
const correr = (...args) => lanzar(...args).fin;

const eventos = () => fs.readFileSync(path.join(casa, 'eventos.jsonl'), 'utf8')
  .trim().split('\n').map((l) => JSON.parse(l));

function dejarIdea(texto, para = 'sesion-1', id = '001') {
  const carpeta = path.join(casa, 'ideas', 'pendientes');
  fs.mkdirSync(carpeta, { recursive: true });
  fs.writeFileSync(path.join(carpeta, `${id}.json`), JSON.stringify({ id, texto, para, proyecto: 'C:\\demo', creada: 1 }));
}
const enCarpeta = (nombre) => fs.readdirSync(path.join(casa, 'ideas', nombre));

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

test('no guarda código, mensajes ni comandos', async () => {
  const secreto = 'CLAVE-SECRETA-123';
  await correr({ ...base, hook_event_name: 'UserPromptSubmit', prompt: secreto });
  await correr({ ...base, hook_event_name: 'PreToolUse', tool_name: 'Bash', tool_input: { command: `echo ${secreto}`, description: 'Saluda' } });
  await correr({ ...base, hook_event_name: 'PostToolUse', tool_name: 'Write', tool_input: { file_path: 'a.js', content: secreto }, tool_response: {} });
  await correr({ ...base, hook_event_name: 'Stop', last_assistant_message: secreto });
  assert.ok(!fs.readFileSync(path.join(casa, 'eventos.jsonl'), 'utf8').includes(secreto));
  assert.equal(eventos()[1].d, 'Saluda');
});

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

test('dos hooks a la vez no duplican la idea', async () => {
  dejarIdea('Solo una vez');
  const entrada = { ...base, hook_event_name: 'PostToolUse', tool_name: 'Read', tool_input: {}, tool_response: {} };
  const salidas = await Promise.all(Array.from({ length: 6 }, () => correr(entrada)));
  assert.equal(salidas.filter((s) => s.salida.includes('Solo una vez')).length, 1);
});

test('una idea para otra sesión no se entrega aquí', async () => {
  dejarIdea('Para otra', 'sesion-2');
  const { salida } = await correr({ ...base, hook_event_name: 'UserPromptSubmit' });
  assert.equal(salida, '');
  assert.equal(enCarpeta('pendientes').length, 1);
});

test('los subagentes no se quedan con las ideas', async () => {
  dejarIdea('Para el principal');
  const { salida } = await correr({ ...base, agent_id: 'sub-1', hook_event_name: 'PostToolUse', tool_name: 'Read', tool_input: {} });
  assert.equal(salida, '');
  assert.equal(eventos()[0].a, 1);
});

test('al terminar, una idea pendiente hace que Claude siga', async () => {
  dejarIdea('Sigue con esto');
  const { salida } = await correr({ ...base, hook_event_name: 'Stop' });
  const respuesta = JSON.parse(salida);
  assert.equal(respuesta.decision, 'block');
  assert.match(respuesta.reason, /Sigue con esto/);
});

test('la espera despierta a Claude con código 2 cuando llega una idea', async () => {
  const espera = lanzar({ ...base, hook_event_name: 'Stop' }, ['esperar']);
  await new Promise((r) => setTimeout(r, 900));
  dejarIdea('Despierta');
  const { codigo, error } = await espera.fin;
  assert.equal(codigo, 2);
  assert.match(error, /Despierta/);
});

test('la espera se retira cuando empieza otro turno', async () => {
  const espera = lanzar({ ...base, hook_event_name: 'Stop' }, ['esperar']);
  await new Promise((r) => setTimeout(r, 900));
  await correr({ ...base, hook_event_name: 'UserPromptSubmit' });
  assert.equal((await espera.fin).codigo, 0);
});

test('en "claude -p" no se queda esperando', async () => {
  for (const env of [{ CLAUDE_CODE_ENTRYPOINT: 'sdk-cli' }, { CLAUDE_CODE_ENTRYPOINT: 'sdk-py' }, { CLAUDE_CODE_ENTRYPOINT: '' }]) {
    const inicio = Date.now();
    assert.equal((await correr({ ...base, hook_event_name: 'Stop' }, ['esperar'], env)).codigo, 0);
    assert.ok(Date.now() - inicio < 1500);
  }
});

test('una entrada rota o un id raro no rompen nada', async () => {
  assert.equal((await correr('esto no es json')).codigo, 0);
  const { codigo } = await correr({ session_id: '../../fuera', cwd: 'x', hook_event_name: 'UserPromptSubmit' });
  assert.equal(codigo, 0);
  assert.equal(eventos()[0].s, '');
});

test('en la nube no hace nada', async () => {
  await correr({ ...base, hook_event_name: 'SessionStart' }, [], { CLAUDE_CODE_REMOTE: 'true' });
  assert.ok(!fs.existsSync(path.join(casa, 'eventos.jsonl')));
});

test('verificar la integridad pasa con lo firmado y detecta un cambio', async () => {
  const manifiesto = path.join(casa, 'integridad.json');
  const env = { CRIATURA_MANIFIESTO: manifiesto };
  await correr('', ['firmar'], env);
  assert.ok(fs.existsSync(manifiesto));
  assert.equal((await correr('', ['verificar'], env)).codigo, 0);

  const m = JSON.parse(fs.readFileSync(manifiesto, 'utf8'));
  const archivo = Object.keys(m.archivos)[0];
  m.archivos[archivo] = 'x'.repeat(64);
  fs.writeFileSync(manifiesto, JSON.stringify(m));
  const roto = await correr('', ['verificar'], env);
  assert.equal(roto.codigo, 1);
  assert.ok(roto.salida.includes(archivo));
});

test('la lista publicada coincide con los archivos, también con saltos de línea de Windows', async () => {
  assert.equal((await correr('', ['verificar'])).codigo, 0, 'falta ejecutar: node plugins/criatura/scripts/hook.mjs firmar');

  const copia = path.join(casa, 'plugin');
  fs.cpSync(path.join(path.dirname(HOOK), '..'), copia, { recursive: true });
  const datos = path.join(copia, 'app', 'Datos.cs');
  fs.writeFileSync(datos, fs.readFileSync(datos, 'utf8').replace(/\r?\n/g, '\r\n'));
  const verificar = () => spawnSync(process.execPath, [path.join(copia, 'scripts', 'hook.mjs'), 'verificar'], { env: { ...process.env, CRIATURA_DIR: casa } }).status;
  assert.equal(verificar(), 0);
  fs.appendFileSync(datos, '// cambio');
  assert.equal(verificar(), 1);
});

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

test('SessionStart avisa si un archivo del plugin no coincide, y calla si no hay manifiesto', async () => {
  const manifiesto = path.join(casa, 'integridad.json');
  fs.writeFileSync(manifiesto, JSON.stringify({ archivos: { 'scripts/hook.mjs': 'x'.repeat(64) } }));
  const aviso = await correr({ ...base, hook_event_name: 'SessionStart' }, [], { CRIATURA_MANIFIESTO: manifiesto });
  assert.match(JSON.parse(aviso.salida).systemMessage, /no coinciden.*scripts\/hook\.mjs/);
  assert.ok(eventos().some((e) => e.e === 'integridad'));

  const limpio = await correr({ ...base, hook_event_name: 'SessionStart' }, [], { CRIATURA_MANIFIESTO: path.join(casa, 'no-existe.json') });
  assert.equal(limpio.salida, '');
});
