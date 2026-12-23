// Pruebas de la extensión de VS Code con un VS Code simulado: qué dice la barra, quién sale y qué se limpia.
// Se ejecutan con: node --test "tests/*.test.mjs"
import assert from 'node:assert/strict';
import fs from 'node:fs';
import Module, { createRequire } from 'node:module';
import os from 'node:os';
import path from 'node:path';
import { after, before, beforeEach, test } from 'node:test';
import { fileURLToPath } from 'node:url';

// Lo que comparten las pruebas: una carpeta temporal que hace de proyecto y de carpeta de datos, la barra de
// estado simulada y los archivos que están a la vista.
const RAIZ = fileURLToPath(new URL('../plugins/criatura/', import.meta.url));
const casa = fs.mkdtempSync(path.join(os.tmpdir(), 'criatura-ext-'));
const EVENTOS = path.join(casa, 'eventos.jsonl');
const barra = { text: '', show() {}, dispose() {} };
const contexto = { subscriptions: [] };
const editores = new Map();
const suscribir = () => ({ dispose() {} });
const dormir = (ms) => new Promise((listo) => { setTimeout(listo, ms); });

const archivo = (nombre) => path.join(casa, nombre);

// Simula un archivo abierto en el editor. Recuerda lo que tiene pintado: tipo de adorno -> líneas.
function abrir(nombre) {
  fs.writeFileSync(archivo(nombre), 'uno\ndos\ntres\n');
  const document = {
    uri: { fsPath: archivo(nombre) }, isDirty: false, lineCount: 4,
    getText: () => fs.readFileSync(archivo(nombre), 'utf8'),
    lineAt: () => ({ range: { end: 0 } }),
  };
  const editor = {
    document, pintado: new Map(), revealRange() {},
    setDecorations(tipo, lugares) {
      if (lugares.length) editor.pintado.set(tipo, lugares);
      else editor.pintado.delete(tipo);
    },
  };
  editores.set(archivo(nombre), editor);
  return editor;
}

// Imita solo la parte de VS Code que usa la extensión, para poder probarla sin abrir el programa.
const vscode = {
  env: { language: 'es' },
  Uri: { file: (f) => ({ fsPath: f }), parse: (texto) => texto },
  Range: class { constructor(...puntos) { this.puntos = puntos; } },
  OverviewRulerLane: { Center: 2 },
  StatusBarAlignment: { Left: 1 },
  TextEditorRevealType: { InCenterIfOutsideViewport: 2 },
  window: {
    get visibleTextEditors() { return [...editores.values()]; },
    createStatusBarItem: () => barra,
    createTextEditorDecorationType: (opciones) => ({ opciones, dispose() {} }),
  },
  workspace: {
    workspaceFolders: [{ uri: { fsPath: casa } }],
    getWorkspaceFolder: (uri) => uri.fsPath.startsWith(casa),
    getConfiguration: () => ({ get: (_, normal) => normal }),
    openTextDocument: async (uri) => editores.get(uri.fsPath).document,
    onDidChangeWorkspaceFolders: suscribir,
    onDidChangeTextDocument: suscribir,
  },
  commands: { registerCommand: suscribir },
};

// Antes de empezar, hace que «vscode» sea la imitación y activa la extensión de verdad. Al final lo deja
// todo como estaba y borra la carpeta.
const cargar = Module._load;
before(() => {
  process.env.CRIATURA_DIR = casa;
  Module._load = (nombre, ...resto) => (nombre === 'vscode' ? vscode : cargar(nombre, ...resto));
  createRequire(import.meta.url)(path.join(RAIZ, 'vscode', 'extension.js')).activate(contexto);
});
after(() => {
  Module._load = cargar;
  contexto.subscriptions.forEach((s) => s.dispose());
  fs.rmSync(casa, { recursive: true, force: true });
});
// Cada prueba empieza sin ayudantes de la anterior.
beforeEach(() => avisar({ e: 'fin' }));

// Escribe eventos en el registro, como haría el puente, y espera a que la extensión los lea.
async function avisar(...eventos) {
  fs.appendFileSync(EVENTOS, eventos.map((e) => `${JSON.stringify({ t: Date.now(), s: 'sesion-1', ...e })}\n`).join(''));
  await dormir(400);
}
// Atajos: Claude empieza a escribir un archivo, termina de escribirlo, y qué mini criatura y qué resaltado
// se ven en un editor.
const escribe = (nombre, mas = {}) => ({ e: 'usa', c: 'escribe', f: archivo(nombre), ...mas });
const escribio = (nombre, mas = {}) => ({ ...escribe(nombre, mas), e: 'hizo', l: 1, n: 2 });
const mini = (editor) => [...editor.pintado.keys()].map((t) => t.opciones.after?.contentIconPath).filter(Boolean)
  .map((uri) => Buffer.from(uri.split(',')[1], 'base64').toString()).join('');
const brillo = (editor) => [...editor.pintado.keys()].map((t) => t.opciones.backgroundColor).filter(Boolean).join(' ');

// Sin ayudantes nada cambia: dice «Claude», sale la criatura naranja y al terminar vuelve al descanso.
test('lo que escribe Claude sale como siempre', async () => {
  const editor = abrir('claude.js');
  await avisar(escribe('claude.js'));
  assert.equal(barra.text, '$(sync~spin) Claude escribe claude.js');
  await avisar(escribio('claude.js'));
  assert.equal(barra.text, '$(squirrel) claude.js:1');
  assert.match(mini(editor), /#E07A52/);
  assert.match(brillo(editor), /^rgba\(224, 122, 82, 0\.18\)$/);
  await avisar({ e: 'termina' });
  assert.equal(barra.text, '$(squirrel) Criatura');
});

// Tecla aparece con su nombre, su color morado y sin lazo. Cuando vuelve, la barra descansa.
test('cada amigo sale con su nombre y su color', async () => {
  const editor = abrir('amigo.js');
  const tecla = { a: 'ag-1', g: 'criatura:tecla' };
  await avisar({ e: 'llega', ...tecla }, escribe('amigo.js', tecla));
  assert.equal(barra.text, '$(sync~spin) Tecla escribe amigo.js');
  await avisar(escribio('amigo.js', tecla));
  assert.equal(barra.text, '$(squirrel) Tecla: amigo.js:1');
  assert.match(mini(editor), /#A98BE0/);
  assert.doesNotMatch(mini(editor), /#E07A52|#FF5D5D/);
  assert.match(brillo(editor), /^rgba\(169, 139, 224, /);
  await avisar({ e: 'vuelve', a: 'ag-1' });
  assert.equal(barra.text, '$(squirrel) Criatura');
});

// La segunda Tecla es Tecli y lleva lazo. Cuando la primera termina, la siguiente puede volver a llamarse
// Tecla.
test('dos iguales se distinguen por el nombre y el lazo, y el sitio queda libre al volver', async () => {
  const editor = abrir('doble.js');
  const [una, otra, tercera] = ['ag-1', 'ag-2', 'ag-3'].map((a) => ({ a, g: 'criatura:tecla' }));
  await avisar({ e: 'llega', ...una }, { e: 'llega', ...otra }, escribio('doble.js', otra));
  assert.equal(barra.text, '$(squirrel) Tecli: doble.js:1');
  assert.match(mini(editor), /#FF5D5D/);
  await avisar({ e: 'vuelve', a: 'ag-1' }, { e: 'llega', ...tercera }, escribe('doble.js', tercera));
  assert.equal(barra.text, '$(sync~spin) Tecla escribe doble.js');
});

// Los avisos no siempre llegan en orden: el último de Chispa, ya terminada, sigue siendo suyo, y la que
// llega después ocupa su sitio.
test('al terminar su encargo deja el sitio, y un aviso atrasado conserva su nombre', async () => {
  abrir('tarde.js');
  const chispa = { a: 'ag-1', g: 'criatura:chispa' };
  await avisar({ e: 'llega', ...chispa }, { e: 'hizo', c: 'agente', g: 'criatura:chispa', de: 'ag-1', fin: 1 }, escribe('tarde.js', chispa));
  assert.equal(barra.text, '$(sync~spin) Chispa escribe tarde.js');
  await avisar({ e: 'llega', a: 'ag-2', g: 'criatura:chispa' }, escribe('tarde.js', { a: 'ag-2', g: 'criatura:chispa' }));
  assert.equal(barra.text, '$(sync~spin) Chispa escribe tarde.js');
});

// Con dos archivos abiertos a la vez, cada resaltado se apaga por su cuenta y no queda ninguno encendido.
test('con dos archivos a la vista, los dos se apagan', async () => {
  const [uno, dos] = [abrir('uno.js'), abrir('dos.js')];
  await avisar(escribio('uno.js'));
  await avisar(escribio('dos.js', { a: 'ag-1', g: 'criatura:lupa' }));
  assert.ok(uno.pintado.size > 0 && dos.pintado.size > 0);
  await dormir(6_500);
  assert.deepEqual([uno.pintado.size, dos.pintado.size], [0, 0]);
});

// Si las versiones no coinciden, a la persona se le quedaría una extensión antigua sin saberlo.
test('el plugin y la extensión llevan la misma versión', () => {
  const version = (rel) => JSON.parse(fs.readFileSync(path.join(RAIZ, rel), 'utf8')).version;
  assert.equal(version('vscode/package.json'), version('.claude-plugin/plugin.json'));
});
