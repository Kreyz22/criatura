// Criatura en VS Code: abre lo que Claude acaba de escribir y recorre las líneas nuevas.
// Lee ~/.criatura/eventos.jsonl, que escriben los hooks del plugin. No usa la red.
'use strict';

// Herramientas de Node para leer archivos y rutas, y la API con la que una extensión habla con VS Code.
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const vscode = require('vscode');

// Dónde está todo dentro de ~/.criatura: el registro de eventos que se lee, el archivo con el que esta
// ventana avisa de que está abierta y el que indica si la criatura del escritorio está despierta.
const CASA = process.env.CRIATURA_DIR || path.join(os.homedir(), '.criatura');
const EVENTOS = path.join(CASA, 'eventos.jsonl');
const PRESENCIA = path.join(CASA, 'vscode', `${process.pid}.json`);
const PID = path.join(CASA, 'criatura.pid');

// Tiempos y límites. Cada cuánto se leen eventos y se avisa de que VS Code sigue abierto; a qué ritmo avanza
// la mini criatura, en cuántos pasos como máximo y cuánto dura el resaltado; cuánto se espera si la persona
// está escribiendo; y cuándo se da por ido a un ayudante.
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

// Ayudas pequeñas: «di» elige el texto en español o en inglés según el idioma de VS Code, y «dormir» espera
// unos milisegundos.
const espanol = vscode.env.language.startsWith('es');
const di = (es, en) => (espanol ? es : en);
const dormir = (ms) => new Promise((listo) => { setTimeout(listo, ms); });

// ---------------------------------------------------------------- la mini criatura

// El dibujo, letra a letra: cada letra es un cuadrito y su color sale de TONOS o de la especie. El punto es
// transparente. PATAS tiene las dos posturas con las que camina.
const CUERPO = ['pplllllpp', 'pppppppps', 'ppopppops', 'ppopppops', 'ppppppppp'];
const PATAS = ['.s.s.s.s.', 's...s...s'];
const TONOS = { a: '#FFC857', o: '#2A1512', r: '#FF9EB5', g: '#7A869E', x: '#FF5D5D' };

// Cómo es cada personaje: sus colores (p piel, l luz, s sombra), su figura y sus nombres, el normal y el del
// doble con lazo. Son los mismos que en el escritorio (app/Dibujo.cs y app/Amigos.cs).
const ESPECIES = {
  criatura: { p: '#E07A52', l: '#F0966F', s: '#B85A38', filas: ['....a....', 'p...s...p', ...CUERPO] },
  lupa: { p: '#7FB2E5', l: '#A8D0F5', s: '#5583B5', filas: ['..p...p..', '..r...r..', ...CUERPO], nombres: ['Lupa', 'Lupi'] },
  tecla: {
    p: '#A98BE0', l: '#C6AEF2', s: '#7A5DB5', nombres: ['Tecla', 'Tecli'],
    filas: ['...l.l...', '.ggggggg.', 'gplllllpg', 'apppppppa', 'apopppopa', 'ppopppops', 'ppppppppp'],
  },
  chispa: { p: '#7CC98F', l: '#A6E3B4', s: '#4F9763', filas: ['..ll.ll..', '....s....', ...CUERPO], nombres: ['Chispa', 'Chispi'] },
};
// Los amigos, en el orden en que ocupan los sitios, y JEFA, la criatura naranja que representa a Claude
// cuando no escribe ningún ayudante.
const AMIGOS = ['lupa', 'tecla', 'chispa'];
const JEFA = { especie: 'criatura', lazo: false, nombre: 'Claude' };

// Convierte un personaje en una imagen SVG de 18 × 16 píxeles que VS Code puede mostrar dentro del editor.
// Recibe quién es y qué postura de patas toca, y devuelve la dirección de la imagen.
function dibujar({ especie, lazo }, patas) {
  const { filas, ...piel } = ESPECIES[especie];
  const tonos = { ...TONOS, ...piel };
  const figura = [...filas, patas];
  // El doble lleva un lazo rojo en la esquina derecha de la cabeza.
  if (lazo) figura[2] = `${figura[2].slice(0, 6)}xrx`;
  // Un rectángulo de 2 × 2 por cada letra que tenga color.
  const cuadros = figura.flatMap((fila, y) => [...fila].map((letra, x) => (
    tonos[letra] ? `<rect x="${x * 2}" y="${y * 2}" width="2" height="2" fill="${tonos[letra]}"/>` : ''
  ))).join('');
  const svg = `<svg xmlns="http://www.w3.org/2000/svg" width="18" height="16" shape-rendering="crispEdges">${cuadros}</svg>`;
  return vscode.Uri.parse(`data:image/svg+xml;base64,${Buffer.from(svg).toString('base64')}`);
}

// Crea el adorno que pone a la mini criatura al final de una línea, en una postura concreta.
const crearMini = (quien, patas) => vscode.window.createTextEditorDecorationType({
  after: { contentIconPath: dibujar(quien, patas), width: '18px', height: '16px', margin: '0 0 0 14px' },
});

// Crea el adorno que resalta las líneas nuevas con el color de quien las escribió. La opacidad permite tener
// varios tonos para apagarlo poco a poco; también marca la zona en la barra de desplazamiento.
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
  // Guarda a cada ayudante por su identificador, con su aspecto y las horas que hacen falta para saber si
  // sigue trabajando.
  constructor() {
    this.ayudantes = new Map();
  }

  // Decide qué amigo encaja con el tipo de ayudante: Lupa busca y lee, Chispa prueba y Tecla hace lo demás.
  static especieDe(tipo) {
    if (/lupa|explor|plan|search|research|review|guide|fetch/i.test(tipo)) return 'lupa';
    if (/chispa|test|verif|build|run|check/i.test(tipo)) return 'chispa';
    return 'tecla';
  }

  // Dice si un ayudante sigue ocupando su sitio: no se ha ido, ha dado señales en los últimos diez minutos
  // y, si interrumpieron a Claude, no lleva más de veinte segundos callado.
  static ocupado(a, ahora) {
    return !a.fuera && ahora - a.ultimo < SIN_NOTICIAS_MS && !(a.duda && ahora - a.duda > DUDA_MS);
  }

  // Pone al día la lista con cada evento: quién llega, quién sigue trabajando y quién ya terminó.
  atender({ e: tipo, s: sesion, a: id, t = Date.now(), g = '', c, de, fin }) {
    // Un ayudante termina cuando avisa de que vuelve o cuando su encargo consta como acabado.
    const acabado = tipo === 'vuelve' ? id : fin && de;
    if (this.ayudantes.has(acabado)) this.ayudantes.get(acabado).fuera = t;
    // Eventos de la conversación principal. Si se cierra, sus ayudantes se van; si la interrumpen, quedan en
    // duda hasta que den señales.
    if (typeof id !== 'string') {
      if (tipo !== 'fin' && tipo !== 'interrumpe') return;
      [...this.ayudantes.values()].filter((a) => a.sesion === sesion && !a.fuera).forEach((a) => {
        if (tipo === 'fin') a.fuera = t;
        else a.duda = t;
      });
      return;
    }
    if (tipo === 'vuelve') return;

    // Si ya se le conoce, solo se anota que sigue vivo. Si es nuevo o vuelve después de irse, se le da un
    // aspecto; un aviso que llega justo después de irse no lo trae de vuelta.
    const conocido = this.ayudantes.get(id);
    if (conocido && Pandilla.ocupado(conocido, t)) {
      conocido.ultimo = t;
      conocido.duda = 0;
    } else if (!conocido || tipo === 'llega' || t - conocido.fuera > AVISO_TARDE_MS) {
      this.vestir(id, sesion, c === 'agente' ? '' : String(g), t); // en un encargo, g es a quién se lo pide
    }
  }

  // Le da a un ayudante su aspecto y su nombre. Prefiere el amigo de su oficio; si está ocupado, usa su
  // doble con lazo o el primero que quede libre.
  vestir(id, sesion, tipo, t) {
    this.ayudantes.delete(id);
    const presentes = [...this.ayudantes].filter(([, a]) => Pandilla.ocupado(a, t));
    // Si la lista crece demasiado, se olvida a los que ya se fueron.
    if (this.ayudantes.size > MAX_AYUDANTES) this.ayudantes = new Map(presentes);
    const suya = Pandilla.especieDe(tipo);
    // Los seis aspectos posibles, tres amigos y sus tres dobles, menos los que ya están en uso.
    const libres = [false, true].flatMap((lazo) => AMIGOS.map((especie) => ({ especie, lazo })))
      .filter((o) => !presentes.some(([, a]) => !a.sinSitio && a.especie === o.especie && a.lazo === o.lazo));
    const elegido = libres.find((o) => o.especie === suya && (tipo.startsWith('criatura:') || !o.lazo)) ?? libres[0];
    // Si no queda ninguno libre, se queda con el nombre genérico «Otro amigo».
    this.ayudantes.set(id, {
      ...(elegido ?? { especie: suya, lazo: false }),
      nombre: elegido ? ESPECIES[elegido.especie].nombres[Number(elegido.lazo)] : di('Otro amigo', 'Another friend'),
      sinSitio: !elegido, sesion, ultimo: t, fuera: 0, duda: 0,
    });
  }

  // Devuelve quién está detrás de un evento. Si no es de un ayudante, es la propia criatura.
  quien(id) {
    return this.ayudantes.get(id) ?? JEFA;
  }
}

// ---------------------------------------------------------------- lectura de eventos

// Lee del registro solo lo que se ha añadido desde la última vez, para no repetir eventos ni releer el
// archivo entero.
class Lector {
  // Empieza por el final: lo que pasó antes de abrir VS Code no se muestra.
  constructor() {
    this.leido = Lector.tamano();
  }

  // Tamaño actual del registro. Si todavía no existe, cuenta como vacío.
  static tamano() {
    try {
      return fs.statSync(EVENTOS).size;
    } catch {
      return 0;
    }
  }

  // Devuelve la lista de eventos nuevos, ya convertidos en objetos.
  nuevos() {
    const total = Lector.tamano();
    // Si el archivo encogió es que el plugin lo vació: se vuelve a empezar desde el principio.
    if (total < this.leido) this.leido = 0;
    if (total === this.leido) return [];

    // Lee solo el trozo añadido y cierra el archivo pase lo que pase.
    const datos = Buffer.alloc(total - this.leido);
    const archivo = fs.openSync(EVENTOS, 'r');
    try {
      fs.readSync(archivo, datos, 0, datos.length, this.leido);
    } finally {
      fs.closeSync(archivo);
    }
    const corte = datos.lastIndexOf(10) + 1; // solo líneas completas
    this.leido += corte;
    // Cada línea es un evento. Si alguna está dañada, se salta y se sigue con las demás.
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

// Muestra en el editor lo que se acaba de escribir: abre el archivo, resalta las líneas nuevas y hace que la
// mini criatura las recorra.
class Seguidor {
  // Los trajes ya creados, el evento que espera su turno, si hay un recorrido en marcha y cuándo tecleó la
  // persona por última vez.
  constructor() {
    this.trajes = new Map();
    this.siguiente = null;
    this.ocupado = false;
    this.ultimaTecla = 0;
    this.turnos = new WeakMap(); // uno por editor: cada archivo se apaga por su cuenta
  }

  // Devuelve los adornos de un personaje, sus dos posturas y sus tres tonos de resaltado. Los crea la
  // primera vez y después los reutiliza.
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

  // Quita del editor cualquier mini criatura y cualquier resaltado que tenga puesto.
  limpiar(editor) {
    for (const { minis, brillos } of this.trajes.values()) [...minis, ...brillos].forEach((d) => editor.setDecorations(d, []));
  }

  // Comprueba que el archivo pertenece al proyecto abierto en esta ventana. Así cada ventana de VS Code solo
  // muestra lo suyo.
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

  // Espera, como mucho un segundo y medio, a que el texto que muestra VS Code coincida con el del disco. Sin
  // esto las líneas señaladas podrían ser las de la versión anterior.
  static async alDia(documento) {
    for (let i = 0; i < 10 && !documento.isDirty; i += 1) {
      const disco = await fs.promises.readFile(documento.uri.fsPath, 'utf8').catch(() => null);
      if (disco === null || disco.replace(/^\uFEFF/, '').replace(/\r\n/g, '\n') === documento.getText().replace(/\r\n/g, '\n')) return;
      await dormir(150);
    }
  }

  // Abre el archivo del evento, o usa el que ya esté a la vista, y empieza el recorrido por las líneas
  // nuevas.
  async mostrar({ f: archivo, l = 1, n = 1, quien }) {
    const uri = vscode.Uri.file(archivo);
    const visible = vscode.window.visibleTextEditors.find((e) => e.document.uri.fsPath.toLowerCase() === uri.fsPath.toLowerCase());
    // Si la persona está escribiendo en otro archivo, no se le cambia de sitio.
    if (!visible && Date.now() - this.ultimaTecla < RESPETO_MS) return;

    let editor;
    // Lo abre sin quitar el foco de donde esté la persona y como vista previa, para no llenar VS Code de
    // pestañas.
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

  // Hace caminar a la mini criatura desde la primera línea nueva hasta la última, resaltando lo que va
  // dejando atrás.
  async recorrer(editor, desde, cuantas, traje) {
    // Prepara el recorrido: anota que este es el último de este editor, ajusta el principio y el final para
    // no salirse del archivo y calcula cuántas líneas avanza en cada paso, para que un cambio enorme no
    // tarde demasiado.
    const turno = {};
    this.turnos.set(editor, turno);
    const ultima = editor.document.lineCount - 1;
    const inicio = Math.min(Math.max(0, desde), ultima);
    const fin = Math.min(inicio + Math.max(1, cuantas) - 1, ultima);
    const salto = Math.ceil((fin - inicio + 1) / PASOS_MAXIMOS);
    this.limpiar(editor);

    // Un paso por vuelta: mueve a la mini criatura, alarga el resaltado y desplaza el editor si la línea no
    // se ve.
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

  // Coloca a la mini criatura al final de una línea y alterna sus dos posturas para que parezca que camina.
  static ponerMini(editor, linea, cuadro, { minis }) {
    const final = editor.document.lineAt(linea).range.end;
    const cual = Math.floor(cuadro / 2) % 2;
    editor.setDecorations(minis[cual], [new vscode.Range(final, final)]);
    editor.setDecorations(minis[1 - cual], []);
  }

  // Espera unos segundos y va aclarando el resaltado hasta quitarlo. Si mientras tanto empezó otro recorrido
  // en el mismo editor, lo deja en sus manos.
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

  // Libera todos los adornos cuando la extensión se cierra.
  dispose() {
    for (const { minis, brillos } of this.trajes.values()) [...minis, ...brillos].forEach((d) => d.dispose());
  }
}

// ---------------------------------------------------------------- activación

// Dice si la criatura del escritorio está despierta: su archivo de latido se ha actualizado hace menos de
// treinta segundos.
function criaturaViva() {
  try {
    return Date.now() - fs.statSync(PID).mtimeMs < 30_000;
  } catch {
    return false;
  }
}

// Orden «Llamar»: deja un aviso en el registro para que la criatura salga. Si está dormida, explica cómo
// despertarla.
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

// Las opciones de Criatura en la configuración de VS Code.
const ajustes = () => vscode.workspace.getConfiguration('criatura');

// Punto de entrada: VS Code llama a esta función al arrancar. Prepara la barra de estado, empieza a leer
// eventos y registra las órdenes.
function activate(contexto) {
  const lector = new Lector();
  const seguidor = new Seguidor();
  const pandilla = new Pandilla();
  // El texto de la barra de estado, abajo a la izquierda. Un clic llama a la criatura.
  const barra = vscode.window.createStatusBarItem(vscode.StatusBarAlignment.Left, 50);
  barra.command = 'criatura.llamar';
  barra.tooltip = di('Llamar a la criatura', 'Call the creature');
  let ultimo = null; // de quién habla la barra
  // Vuelve al texto de descanso cuando no hay nadie escribiendo.
  const reposo = () => { barra.text = '$(squirrel) Criatura'; ultimo = null; };
  reposo();
  barra.show();

  // Deja escrito qué carpetas tiene abiertas esta ventana. Así la criatura sabe que la extensión está activa
  // y no abre los archivos por su cuenta.
  const presentarse = () => {
    const carpetas = (vscode.workspace.workspaceFolders ?? []).map((c) => c.uri.fsPath);
    try {
      fs.mkdirSync(path.dirname(PRESENCIA), { recursive: true });
      fs.writeFileSync(PRESENCIA, JSON.stringify({ carpetas }));
    } catch { /* la próxima vez será */ }
  };
  presentarse();

  // Qué hacer con cada evento: actualiza la barra de estado y, si alguien terminó de escribir un archivo de
  // este proyecto, lo muestra.
  const atender = (evento) => {
    pandilla.atender(evento);
    // Al terminar el turno, o cuando vuelve el ayudante del que hablaba la barra, se queda en descanso.
    if (evento.e === 'termina' || evento.e === 'interrumpe' || evento.e === 'fin') reposo();
    if (evento.e === 'vuelve' && evento.a === ultimo) reposo();
    if (evento.c !== 'escribe' || !evento.f || !seguidor.esMio(evento.f)) return;
    // A partir de aquí solo llegan escrituras en archivos de este proyecto. La barra dice quién escribe y
    // dónde; al acabar indica la línea y, si «seguir» está activado, empieza el recorrido.
    const nombre = path.basename(evento.f);
    const quien = pandilla.quien(evento.a);
    if (evento.e === 'usa' || evento.e === 'hizo') ultimo = evento.a ?? null;
    if (evento.e === 'usa') barra.text = `$(sync~spin) ${quien.nombre} ${di('escribe', 'is writing')} ${nombre}`;
    if (evento.e === 'hizo') {
      barra.text = `$(squirrel) ${quien === JEFA ? '' : `${quien.nombre}: `}${nombre}:${evento.l ?? 1}`;
      if (ajustes().get('seguir', true)) seguidor.encolar({ ...evento, quien });
    }
  };

  // Dos relojes: uno lee los eventos nuevos y otro renueva el aviso de que esta ventana sigue abierta.
  const lectura = setInterval(() => {
    try {
      lector.nuevos().forEach(atender);
    } catch { /* archivo ocupado: se reintenta en la próxima vuelta */ }
  }, CADA_LECTURA_MS);
  const presencia = setInterval(presentarse, CADA_PRESENCIA_MS);

  // Todo lo que VS Code debe cerrar al apagar la extensión: la barra, los adornos, las órdenes, los avisos y
  // los relojes.
  contexto.subscriptions.push(
    barra,
    seguidor,
    vscode.commands.registerCommand('criatura.llamar', llamar),
    // Orden «Seguir o dejar de seguir»: cambia la opción y confirma el cambio en la barra de estado.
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

// Lo que VS Code usa de este archivo. Al apagarse no hay nada más que hacer, porque las suscripciones se
// cierran solas.
module.exports = { activate, deactivate() {} };
