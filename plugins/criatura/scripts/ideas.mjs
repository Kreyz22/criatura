// Lista las ideas que siguen sin atender o marca una como hecha.
//   node ideas.mjs listar
//   node ideas.mjs hecha <id>

import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';

const CASA = process.env.CRIATURA_DIR || path.join(os.homedir(), '.criatura');
const PENDIENTES = path.join(CASA, 'ideas', 'pendientes');
const ENTREGADAS = path.join(CASA, 'ideas', 'entregadas');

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

const [orden = 'listar', id] = process.argv.slice(2);
const ideas = leerPendientes();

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
} else {
  for (const { id: clave, texto, proyecto, creada } of ideas) {
    const fecha = new Date(creada).toLocaleString();
    console.log(`[${clave}] ${fecha}${proyecto ? ` · ${proyecto}` : ''}\n${texto}\n`);
  }
}
