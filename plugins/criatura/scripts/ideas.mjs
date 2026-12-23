// Lista las ideas que siguen sin atender o marca una como hecha.
//   node ideas.mjs listar
//   node ideas.mjs hecha <id>

// Herramientas de Node para trabajar con archivos y rutas.
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';

// Carpetas donde la criatura guarda las ideas: las que esperan y las que ya se atendieron.
const CASA = process.env.CRIATURA_DIR || path.join(os.homedir(), '.criatura');
const PENDIENTES = path.join(CASA, 'ideas', 'pendientes');
const ENTREGADAS = path.join(CASA, 'ideas', 'entregadas');

// Lee todas las ideas pendientes, de la más antigua a la más nueva. Si un archivo está dañado, lo salta en
// lugar de fallar.
function leerPendientes() {
  if (!fs.existsSync(PENDIENTES)) return [];
  return fs.readdirSync(PENDIENTES).filter((n) => n.endsWith('.json')).sort().flatMap((nombre) => {
    try {
      return [{ nombre, ...JSON.parse(fs.readFileSync(path.join(PENDIENTES, nombre), 'utf8')) }];
    } catch {
      return [];
    }
  });
}

// Qué pidió la persona, «listar» si no dice nada, y las ideas que hay en este momento.
const [orden = 'listar', id] = process.argv.slice(2);
const ideas = leerPendientes();

// Marcar una idea como hecha: la busca por su id y mueve su archivo a la carpeta de entregadas, sin
// borrarlo. Si el id no existe, avisa y termina con error.
if (orden === 'hecha') {
  const idea = ideas.find((i) => i.id === id);
  if (!idea) {
    console.error(`No hay ninguna idea pendiente con el id ${id}.`);
    process.exitCode = 1;
  } else {
    fs.mkdirSync(ENTREGADAS, { recursive: true });
    fs.renameSync(path.join(PENDIENTES, idea.nombre), path.join(ENTREGADAS, idea.nombre));
    console.log(`Idea ${id} marcada como hecha.`);
  }
} else if (ideas.length === 0) {
  console.log('No hay ideas pendientes.');
// Listar: escribe cada idea con su id, su fecha y su proyecto. Claude lee esta salida para enseñártela.
} else {
  for (const { id: clave, texto, proyecto, creada } of ideas) {
    const fecha = new Date(creada).toLocaleString();
    console.log(`[${clave}] ${fecha}${proyecto ? ` · ${proyecto}` : ''}\n${texto}\n`);
  }
}
