// Criatura en VS Code: abre lo que Claude acaba de escribir y recorre las líneas nuevas.
// Lee ~/.criatura/eventos.jsonl, que escriben los hooks del plugin. No usa la red.
'use strict';

const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const vscode = require('vscode');

const CASA = process.env.CRIATURA_DIR || path.join(os.homedir(), '.criatura');
const EVENTOS = path.join(CASA, 'eventos.jsonl');
const PRESENCIA = path.join(CASA, 'vscode', `${process.pid}.json`);
const PID = path.join(CASA, 'criatura.pid');

const CADA_LECTURA_MS = 250;
const CADA_PRESENCIA_MS = 10_000;
const PASO_MS = 90;
const PASOS_MAXIMOS = 40;
const BRILLO_MS = 4_000;
const DESVANECER_MS = 500;
const RESPETO_MS = 4_000;
const NIVELES = [0.18, 0.11, 0.05];

const espanol = vscode.env.language.startsWith('es');
const di = (es, en) => (espanol ? es : en);
const dormir = (ms) => new Promise((listo) => { setTimeout(listo, ms); });

// ---------------------------------------------------------------- la mini criatura

const FILAS = [
  '....a....',
  'p...s...p',
  'pplllllpp',
  'pppppppps',
  'ppopppops',
  'ppopppops',
  'ppppppppp',
];
const TONOS = { a: '#FFC857', p: '#E07A52', l: '#F0966F', s: '#B85A38', o: '#2A1512' };
const PATAS = ['.s.s.s.s.', 's...s...s'];

function dibujar(patas) {
  const cuadros = [...FILAS, patas].flatMap((fila, y) => [...fila].map((letra, x) => (
    TONOS[letra] ? `<rect x="${x * 2}" y="${y * 2}" width="2" height="2" fill="${TONOS[letra]}"/>` : ''
  ))).join('');
  const svg = `<svg xmlns="http://www.w3.org/2000/svg" width="18" height="16" shape-rendering="crispEdges">${cuadros}</svg>`;
  return vscode.Uri.parse(`data:image/svg+xml;base64,${Buffer.from(svg).toString('base64')}`);
}

const crearMini = (patas) => vscode.window.createTextEditorDecorationType({
  after: { contentIconPath: dibujar(patas), width: '18px', height: '16px', margin: '0 0 0 14px' },
});

const crearBrillo = (opacidad) => vscode.window.createTextEditorDecorationType({
  isWholeLine: true,
  backgroundColor: `rgba(224, 122, 82, ${opacidad})`,
  overviewRulerColor: 'rgba(224, 122, 82, 0.8)',
  overviewRulerLane: vscode.OverviewRulerLane.Center,
});

// ---------------------------------------------------------------- lectura de eventos

class Lector {
  constructor() {
    this.leido = Lector.tamano();
  }

  static tamano() {
    try {
      return fs.statSync(EVENTOS).size;
    } catch {
      return 0;
    }
  }

  nuevos() {
    const total = Lector.tamano();
    if (total < this.leido) this.leido = 0;
    if (total === this.leido) return [];

    const datos = Buffer.alloc(total - this.leido);
    const archivo = fs.openSync(EVENTOS, 'r');
    try {
      fs.readSync(archivo, datos, 0, datos.length, this.leido);
    } finally {
      fs.closeSync(archivo);
    }
    const corte = datos.lastIndexOf(10) + 1; // solo líneas completas
    this.leido += corte;
    return datos.toString('utf8', 0, corte).split('\n').flatMap((linea) => {
      try {
        return linea ? [JSON.parse(linea)] : [];
      } catch {
        return [];
      }
    });
  }
}

// ---------------------------------------------------------------- mostrar el código

class Seguidor {
  constructor() {
    this.minis = PATAS.map(crearMini);
    this.brillos = NIVELES.map(crearBrillo);
    this.siguiente = null;
    this.ocupado = false;
    this.ultimaTecla = 0;
    this.turno = 0;
  }

  esMio(archivo) {
    const uri = vscode.Uri.file(archivo);
    return Boolean(vscode.workspace.getWorkspaceFolder(uri));
  }

  // Si llegan varias ediciones seguidas se muestra la más reciente, sin acumular retraso.
  async encolar(evento) {
    this.siguiente = evento;
    if (this.ocupado) return;
    this.ocupado = true;
    try {
      while (this.siguiente) {
        const actual = this.siguiente;
        this.siguiente = null;
        await this.mostrar(actual);
      }
    } finally {
      this.ocupado = false;
    }
  }

  // No tapa la conversación con Claude: busca una columna que no esté mostrando un panel web.
  static columna() {
    const grupos = vscode.window.tabGroups.all;
    const libre = (g) => !(g.activeTab?.input instanceof vscode.TabInputWebview);
    const activo = vscode.window.tabGroups.activeTabGroup;
    const elegido = libre(activo) ? activo : grupos.find(libre);
    return elegido?.viewColumn ?? vscode.ViewColumn.Beside;
  }

  static async alDia(documento) {
    for (let i = 0; i < 10 && !documento.isDirty; i += 1) {
      const disco = await fs.promises.readFile(documento.uri.fsPath, 'utf8').catch(() => null);
      if (disco === null || disco.replace(/^\uFEFF/, '').replace(/\r\n/g, '\n') === documento.getText().replace(/\r\n/g, '\n')) return;
      await dormir(150);
    }
  }

  async mostrar({ f: archivo, l = 1, n = 1 }) {
    const uri = vscode.Uri.file(archivo);
    const visible = vscode.window.visibleTextEditors.find((e) => e.document.uri.fsPath.toLowerCase() === uri.fsPath.toLowerCase());
    // Si la persona está escribiendo en otro archivo, no se le cambia de sitio.
    if (!visible && Date.now() - this.ultimaTecla < RESPETO_MS) return;

    let editor;
    try {
      const documento = await vscode.workspace.openTextDocument(uri);
      await Seguidor.alDia(documento);
      editor = visible ?? await vscode.window.showTextDocument(documento, {
        preserveFocus: true, preview: true, viewColumn: Seguidor.columna(),
      });
    } catch {
      return; // binario, borrado o demasiado grande para el editor
    }
    await this.recorrer(editor, l - 1, n);
  }

  async recorrer(editor, desde, cuantas) {
    this.turno += 1;
    const { turno } = this;
    const ultima = editor.document.lineCount - 1;
    const inicio = Math.min(Math.max(0, desde), ultima);
    const fin = Math.min(inicio + Math.max(1, cuantas) - 1, ultima);
    const salto = Math.ceil((fin - inicio + 1) / PASOS_MAXIMOS);
    this.brillos.forEach((b) => editor.setDecorations(b, []));

    let cuadro = 0;
    for (let linea = inicio; ; linea = Math.min(fin, linea + salto)) {
      this.ponerMini(editor, linea, cuadro);
      editor.setDecorations(this.brillos[0], [new vscode.Range(inicio, 0, linea, 0)]);
      editor.revealRange(new vscode.Range(linea, 0, linea, 0), vscode.TextEditorRevealType.InCenterIfOutsideViewport);
      cuadro += 1;
      if (linea >= fin) break;
      await dormir(PASO_MS);
    }
    this.apagar(editor, inicio, fin, turno);
  }

  ponerMini(editor, linea, cuadro) {
    const final = editor.document.lineAt(linea).range.end;
    const cual = Math.floor(cuadro / 2) % 2;
    editor.setDecorations(this.minis[cual], [new vscode.Range(final, final)]);
    editor.setDecorations(this.minis[1 - cual], []);
  }

  async apagar(editor, inicio, fin, turno) {
    await dormir(BRILLO_MS);
    for (let nivel = 1; nivel <= this.brillos.length; nivel += 1) {
      if (turno !== this.turno) break;
      editor.setDecorations(this.brillos[nivel - 1], []);
      if (this.brillos[nivel]) editor.setDecorations(this.brillos[nivel], [new vscode.Range(inicio, 0, fin, 0)]);
      await dormir(DESVANECER_MS);
    }
    if (turno === this.turno) this.minis.forEach((m) => editor.setDecorations(m, []));
  }

  dispose() {
    [...this.minis, ...this.brillos].forEach((d) => d.dispose());
  }
}

// ---------------------------------------------------------------- activación

function criaturaViva() {
  try {
    return Date.now() - fs.statSync(PID).mtimeMs < 30_000;
  } catch {
    return false;
  }
}

function llamar() {
  if (!criaturaViva()) {
    vscode.window.showInformationMessage(di(
      'La criatura está dormida. Escribe /criatura:llamar en Claude para despertarla.',
      'The creature is asleep. Type /criatura:llamar in Claude to wake it.',
    ));
    return;
  }
  fs.appendFileSync(EVENTOS, `${JSON.stringify({ t: Date.now(), e: 'llamar', s: '', p: '' })}\n`);
}

const ajustes = () => vscode.workspace.getConfiguration('criatura');

function activate(contexto) {
  const lector = new Lector();
  const seguidor = new Seguidor();
  const barra = vscode.window.createStatusBarItem(vscode.StatusBarAlignment.Left, 50);
  barra.command = 'criatura.llamar';
  barra.tooltip = di('Llamar a la criatura', 'Call the creature');
  const reposo = () => { barra.text = '$(squirrel) Criatura'; };
  reposo();
  barra.show();

  const presentarse = () => {
    const carpetas = (vscode.workspace.workspaceFolders ?? []).map((c) => c.uri.fsPath);
    try {
      fs.mkdirSync(path.dirname(PRESENCIA), { recursive: true });
      fs.writeFileSync(PRESENCIA, JSON.stringify({ carpetas }));
    } catch { /* la próxima vez será */ }
  };
  presentarse();

  const atender = (evento) => {
    if (evento.e === 'termina' || evento.e === 'interrumpe' || evento.e === 'fin') reposo();
    if (evento.c !== 'escribe' || !evento.f || !seguidor.esMio(evento.f)) return;
    const nombre = path.basename(evento.f);
    if (evento.e === 'usa') barra.text = `$(sync~spin) ${di('Claude escribe', 'Claude is writing')} ${nombre}`;
    if (evento.e === 'hizo') {
      barra.text = `$(squirrel) ${nombre}:${evento.l ?? 1}`;
      if (ajustes().get('seguir', true)) seguidor.encolar(evento);
    }
  };

  const lectura = setInterval(() => {
    try {
      lector.nuevos().forEach(atender);
    } catch { /* archivo ocupado: se reintenta en la próxima vuelta */ }
  }, CADA_LECTURA_MS);
  const presencia = setInterval(presentarse, CADA_PRESENCIA_MS);

  contexto.subscriptions.push(
    barra,
    seguidor,
    vscode.commands.registerCommand('criatura.llamar', llamar),
    vscode.commands.registerCommand('criatura.seguir', async () => {
      const activo = !ajustes().get('seguir', true);
      await ajustes().update('seguir', activo, vscode.ConfigurationTarget.Global);
      vscode.window.setStatusBarMessage(activo
        ? di('La criatura sigue a Claude', 'Following Claude')
        : di('La criatura ya no sigue a Claude', 'No longer following Claude'), 3000);
    }),
    vscode.workspace.onDidChangeWorkspaceFolders(presentarse),
    vscode.workspace.onDidChangeTextDocument((e) => {
      // Un documento "sucio" lo cambió la persona; los cambios de Claude llegan ya guardados.
      if (e.document.isDirty && e.document.uri.scheme === 'file') seguidor.ultimaTecla = Date.now();
    }),
    { dispose: () => { clearInterval(lectura); clearInterval(presencia); fs.rmSync(PRESENCIA, { force: true }); } },
  );
}

module.exports = { activate, deactivate() {} };
