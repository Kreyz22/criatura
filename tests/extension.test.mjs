// La extensión de VS Code con un VS Code simulado: qué dice la barra, quién sale y qué se limpia.
import assert from 'node:assert/strict';
import fs from 'node:fs';
import Module, { createRequire } from 'node:module';
import os from 'node:os';
import path from 'node:path';
import { after, before, beforeEach, test } from 'node:test';
import { fileURLToPath } from 'node:url';

const RAIZ = fileURLToPath(new URL('../plugins/criatura/', import.meta.url));
const casa = fs.mkdtempSync(path.join(os.tmpdir(), 'criatura-ext-'));
const EVENTOS = path.join(casa, 'eventos.jsonl');
const barra = { text: '', show() {}, dispose() {} };
const contexto = { subscriptions: [] };
const editores = new Map();
const suscribir = () => ({ dispose() {} });
const dormir = (ms) => new Promise((listo) => { setTimeout(listo, ms); });

const archivo = (nombre) => path.join(casa, nombre);

// Cada editor recuerda lo que tiene pintado: tipo de adorno -> líneas.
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
beforeEach(() => avisar({ e: 'fin' }));

async function avisar(...eventos) {
  fs.appendFileSync(EVENTOS, eventos.map((e) => `${JSON.stringify({ t: Date.now(), s: 'sesion-1', ...e })}\n`).join(''));
  await dormir(400);
}
const escribe = (nombre, mas = {}) => ({ e: 'usa', c: 'escribe', f: archivo(nombre), ...mas });
const escribio = (nombre, mas = {}) => ({ ...escribe(nombre, mas), e: 'hizo', l: 1, n: 2 });
const mini = (editor) => [...editor.pintado.keys()].map((t) => t.opciones.after?.contentIconPath).filter(Boolean)
  .map((uri) => Buffer.from(uri.split(',')[1], 'base64').toString()).join('');
const brillo = (editor) => [...editor.pintado.keys()].map((t) => t.opciones.backgroundColor).filter(Boolean).join(' ');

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

test('dos iguales se distinguen por el nombre y el lazo, y el sitio queda libre al volver', async () => {
  const editor = abrir('doble.js');
  const [una, otra, tercera] = ['ag-1', 'ag-2', 'ag-3'].map((a) => ({ a, g: 'criatura:tecla' }));
  await avisar({ e: 'llega', ...una }, { e: 'llega', ...otra }, escribio('doble.js', otra));
  assert.equal(barra.text, '$(squirrel) Tecli: doble.js:1');
  assert.match(mini(editor), /#FF5D5D/);
  await avisar({ e: 'vuelve', a: 'ag-1' }, { e: 'llega', ...tercera }, escribe('doble.js', tercera));
  assert.equal(barra.text, '$(sync~spin) Tecla escribe doble.js');
});

test('al terminar su encargo deja el sitio, y un aviso atrasado conserva su nombre', async () => {
  abrir('tarde.js');
  const chispa = { a: 'ag-1', g: 'criatura:chispa' };
  await avisar({ e: 'llega', ...chispa }, { e: 'hizo', c: 'agente', g: 'criatura:chispa', de: 'ag-1', fin: 1 }, escribe('tarde.js', chispa));
  assert.equal(barra.text, '$(sync~spin) Chispa escribe tarde.js');
  await avisar({ e: 'llega', a: 'ag-2', g: 'criatura:chispa' }, escribe('tarde.js', { a: 'ag-2', g: 'criatura:chispa' }));
  assert.equal(barra.text, '$(sync~spin) Chispa escribe tarde.js');
});

test('con dos archivos a la vista, los dos se apagan', async () => {
  const [uno, dos] = [abrir('uno.js'), abrir('dos.js')];
  await avisar(escribio('uno.js'));
  await avisar(escribio('dos.js', { a: 'ag-1', g: 'criatura:lupa' }));
  assert.ok(uno.pintado.size > 0 && dos.pintado.size > 0);
  await dormir(6_500);
  assert.deepEqual([uno.pintado.size, dos.pintado.size], [0, 0]);
});

test('el plugin y la extensión llevan la misma versión', () => {
  const version = (rel) => JSON.parse(fs.readFileSync(path.join(RAIZ, rel), 'utf8')).version;
  assert.equal(version('vscode/package.json'), version('.claude-plugin/plugin.json'));
});
