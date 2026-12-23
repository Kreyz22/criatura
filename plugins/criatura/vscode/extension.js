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
const SIN_NOTICIAS_MS = 600_000;
const DUDA_MS = 20_000;
const AVISO_TARDE_MS = 3_000;
const MAX_AYUDANTES = 60;

const espanol = vscode.env.language.startsWith('es');
const di = (es, en) => (espanol ? es : en);
const dormir = (ms) => new Promise((listo) => { setTimeout(listo, ms); });

// ---------------------------------------------------------------- la mini criatura

const CUERPO = ['pplllllpp', 'pppppppps', 'ppopppops', 'ppopppops', 'ppppppppp'];
const PATAS = ['.s.s.s.s.', 's...s...s'];
const TONOS = { a: '#FFC857', o: '#2A1512', r: '#FF9EB5', g: '#7A869E', x: '#FF5D5D' };

// Los mismos colores y nombres que en el escritorio (app/Dibujo.cs y app/Amigos.cs).
const ESPECIES = {
  criatura: { p: '#E07A52', l: '#F0966F', s: '#B85A38', filas: ['....a....', 'p...s...p', ...CUERPO] },
  lupa: { p: '#7FB2E5', l: '#A8D0F5', s: '#5583B5', filas: ['..p...p..', '..r...r..', ...CUERPO], nombres: ['Lupa', 'Lupi'] },
  tecla: {
    p: '#A98BE0', l: '#C6AEF2', s: '#7A5DB5', nombres: ['Tecla', 'Tecli'],
    filas: ['...l.l...', '.ggggggg.', 'gplllllpg', 'apppppppa', 'apopppopa', 'ppopppops', 'ppppppppp'],
  },
  chispa: { p: '#7CC98F', l: '#A6E3B4', s: '#4F9763', filas: ['..ll.ll..', '....s....', ...CUERPO], nombres: ['Chispa', 'Chispi'] },
};
const AMIGOS = ['lupa', 'tecla', 'chispa'];
const JEFA = { especie: 'criatura', lazo: false, nombre: 'Claude' };

function dibujar({ especie, lazo }, patas) {
  const { filas, ...piel } = ESPECIES[especie];
  const tonos = { ...TONOS, ...piel };
  const figura = [...filas, patas];
  if (lazo) figura[2] = `${figura[2].slice(0, 6)}xrx`;
  const cuadros = figura.flatMap((fila, y) => [...fila].map((letra, x) => (
    tonos[letra] ? `<rect x="${x * 2}" y="${y * 2}" width="2" height="2" fill="${tonos[letra]}"/>` : ''
  ))).join('');
  const svg = `<svg xmlns="http://www.w3.org/2000/svg" width="18" height="16" shape-rendering="crispEdges">${cuadros}</svg>`;
  return vscode.Uri.parse(`data:image/svg+xml;base64,${Buffer.from(svg).toString('base64')}`);
}

const crearMini = (quien, patas) => vscode.window.createTextEditorDecorationType({
  after: { contentIconPath: dibujar(quien, patas), width: '18px', height: '16px', margin: '0 0 0 14px' },
});

function crearBrillo({ especie }, opacidad) {
  const rgb = ESPECIES[especie].p.match(/[0-9A-F]{2}/g).map((par) => parseInt(par, 16)).join(', ');
  return vscode.window.createTextEditorDecorationType({
    isWholeLine: true,
    backgroundColor: `rgba(${rgb}, ${opacidad})`,
    overviewRulerColor: `rgba(${rgb}, 0.8)`,
    overviewRulerLane: vscode.OverviewRulerLane.Center,
  });
}

// ---------------------------------------------------------------- quién escribe

// Reparte los amigos igual que el escritorio, para que cada uno se llame igual en los dos sitios.
class Pandilla {
  constructor() {
    this.ayudantes = new Map();
  }

  static especieDe(tipo) {
    if (/lupa|explor|plan|search|research|review|guide|fetch/i.test(tipo)) return 'lupa';
    if (/chispa|test|verif|build|run|check/i.test(tipo)) return 'chispa';
    return 'tecla';
  }

  static ocupado(a, ahora) {
    return !a.fuera && ahora - a.ultimo < SIN_NOTICIAS_MS && !(a.duda && ahora - a.duda > DUDA_MS);
  }

  atender({ e: tipo, s: sesion, a: id, t = Date.now(), g = '', c, de, fin }) {
    const acabado = tipo === 'vuelve' ? id : fin && de;
    if (this.ayudantes.has(acabado)) this.ayudantes.get(acabado).fuera = t;
    if (typeof id !== 'string') {
      if (tipo !== 'fin' && tipo !== 'interrumpe') return;
      [...this.ayudantes.values()].filter((a) => a.sesion === sesion && !a.fuera).forEach((a) => {
        if (tipo === 'fin') a.fuera = t;
        else a.duda = t;
      });
      return;
    }
    if (tipo === 'vuelve') return;

    const conocido = this.ayudantes.get(id);
    if (conocido && Pandilla.ocupado(conocido, t)) {
      conocido.ultimo = t;
      conocido.duda = 0;
    } else if (!conocido || tipo === 'llega' || t - conocido.fuera > AVISO_TARDE_MS) {
      this.vestir(id, sesion, c === 'agente' ? '' : String(g), t); // en un encargo, g es a quién se lo pide
    }
  }

  vestir(id, sesion, tipo, t) {
    this.ayudantes.delete(id);
    const presentes = [...this.ayudantes].filter(([, a]) => Pandilla.ocupado(a, t));
    if (this.ayudantes.size > MAX_AYUDANTES) this.ayudantes = new Map(presentes);
    const suya = Pandilla.especieDe(tipo);
    const libres = [false, true].flatMap((lazo) => AMIGOS.map((especie) => ({ especie, lazo })))
      .filter((o) => !presentes.some(([, a]) => !a.sinSitio && a.especie === o.especie && a.lazo === o.lazo));
    const elegido = libres.find((o) => o.especie === suya && (tipo.startsWith('criatura:') || !o.lazo)) ?? libres[0];
    this.ayudantes.set(id, {
      ...(elegido ?? { especie: suya, lazo: false }),
      nombre: elegido ? ESPECIES[elegido.especie].nombres[Number(elegido.lazo)] : di('Otro amigo', 'Another friend'),
      sinSitio: !elegido, sesion, ultimo: t, fuera: 0, duda: 0,
    });
  }

  quien(id) {
    return this.ayudantes.get(id) ?? JEFA;
  }
}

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
    this.trajes = new Map();
    this.siguiente = null;
    this.ocupado = false;
    this.ultimaTecla = 0;
    this.turnos = new WeakMap(); // uno por editor: cada archivo se apaga por su cuenta
  }

  traje(quien) {
    const clave = `${quien.especie}${quien.lazo ? '+lazo' : ''}`;
    if (!this.trajes.has(clave)) {
      this.trajes.set(clave, {
        minis: PATAS.map((patas) => crearMini(quien, patas)),
        brillos: NIVELES.map((opacidad) => crearBrillo(quien, opacidad)),
      });
    }
    return this.trajes.get(clave);
  }

  limpiar(editor) {
    for (const { minis, brillos } of this.trajes.values()) [...minis, ...brillos].forEach((d) => editor.setDecorations(d, []));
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

  async mostrar({ f: archivo, l = 1, n = 1, quien }) {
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
    await this.recorrer(editor, l - 1, n, this.traje(quien));
  }

  async recorrer(editor, desde, cuantas, traje) {
    const turno = {};
    this.turnos.set(editor, turno);
    const ultima = editor.document.lineCount - 1;
    const inicio = Math.min(Math.max(0, desde), ultima);
    const fin = Math.min(inicio + Math.max(1, cuantas) - 1, ultima);
    const salto = Math.ceil((fin - inicio + 1) / PASOS_MAXIMOS);
    this.limpiar(editor);

    let cuadro = 0;
    for (let linea = inicio; ; linea = Math.min(fin, linea + salto)) {
      Seguidor.ponerMini(editor, linea, cuadro, traje);
      editor.setDecorations(traje.brillos[0], [new vscode.Range(inicio, 0, linea, 0)]);
      editor.revealRange(new vscode.Range(linea, 0, linea, 0), vscode.TextEditorRevealType.InCenterIfOutsideViewport);
      cuadro += 1;
      if (linea >= fin) break;
      await dormir(PASO_MS);
    }
    this.apagar(editor, inicio, fin, turno, traje);
  }

  static ponerMini(editor, linea, cuadro, { minis }) {
    const final = editor.document.lineAt(linea).range.end;
    const cual = Math.floor(cuadro / 2) % 2;
    editor.setDecorations(minis[cual], [new vscode.Range(final, final)]);
    editor.setDecorations(minis[1 - cual], []);
  }

  async apagar(editor, inicio, fin, turno, { brillos }) {
    await dormir(BRILLO_MS);
    for (let nivel = 1; nivel <= brillos.length; nivel += 1) {
      if (this.turnos.get(editor) !== turno) return;
      editor.setDecorations(brillos[nivel - 1], []);
      if (brillos[nivel]) editor.setDecorations(brillos[nivel], [new vscode.Range(inicio, 0, fin, 0)]);
      await dormir(DESVANECER_MS);
    }
    if (this.turnos.get(editor) === turno) this.limpiar(editor);
  }

  dispose() {
    for (const { minis, brillos } of this.trajes.values()) [...minis, ...brillos].forEach((d) => d.dispose());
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
  const pandilla = new Pandilla();
  const barra = vscode.window.createStatusBarItem(vscode.StatusBarAlignment.Left, 50);
  barra.command = 'criatura.llamar';
  barra.tooltip = di('Llamar a la criatura', 'Call the creature');
  let ultimo = null; // de quién habla la barra
  const reposo = () => { barra.text = '$(squirrel) Criatura'; ultimo = null; };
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
    pandilla.atender(evento);
    if (evento.e === 'termina' || evento.e === 'interrumpe' || evento.e === 'fin') reposo();
    if (evento.e === 'vuelve' && evento.a === ultimo) reposo();
    if (evento.c !== 'escribe' || !evento.f || !seguidor.esMio(evento.f)) return;
    const nombre = path.basename(evento.f);
    const quien = pandilla.quien(evento.a);
    if (evento.e === 'usa' || evento.e === 'hizo') ultimo = evento.a ?? null;
    if (evento.e === 'usa') barra.text = `$(sync~spin) ${quien.nombre} ${di('escribe', 'is writing')} ${nombre}`;
    if (evento.e === 'hizo') {
      barra.text = `$(squirrel) ${quien === JEFA ? '' : `${quien.nombre}: `}${nombre}:${evento.l ?? 1}`;
      if (ajustes().get('seguir', true)) seguidor.encolar({ ...evento, quien });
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
