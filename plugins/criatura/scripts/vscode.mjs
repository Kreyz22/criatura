// Instala la extensión de VS Code que viene en este plugin (carpeta vscode/).
// La empaqueta en un .vsix temporal y se la pasa a "code --install-extension".
// No descarga nada.   Uso:  node vscode.mjs [--solo-paquete archivo.vsix]

// Herramientas de Node: lanzar programas, leer y escribir archivos, rutas, y crc32, la suma de control que
// exige el formato zip.
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { crc32 } from 'node:zlib';

// De dónde salen los archivos de la extensión y cuáles se incluyen en el paquete.
const ORIGEN = path.join(path.dirname(fileURLToPath(import.meta.url)), '..', 'vscode');
const ARCHIVOS = ['package.json', 'extension.js'];

// ---------------------------------------------------------------- zip sin comprimir

// Crea un archivo zip en memoria, sin comprimir. Un .vsix es un zip con otro nombre, y hacerlo aquí evita
// depender de programas externos. Recibe pares [nombre, texto] y devuelve los bytes.
function zip(entradas) {
  const cuerpos = [];
  const indice = [];
  let posicion = 0;
  // Por cada archivo escribe su ficha (versión, fecha, suma de control y tamaños) seguida del contenido, y
  // prepara su entrada para el índice del final.
  for (const [nombre, texto] of entradas) {
    const datos = Buffer.from(texto);
    const etiqueta = Buffer.from(nombre);
    const comun = Buffer.alloc(26);
    comun.writeUInt16LE(20, 0); // versión necesaria
    comun.writeUInt16LE(0x0800, 2); // nombres en UTF-8
    comun.writeUInt16LE(0x21, 8); // fecha: 1980-01-01
    comun.writeUInt32LE(crc32(datos), 10);
    comun.writeUInt32LE(datos.length, 14);
    comun.writeUInt32LE(datos.length, 18);
    comun.writeUInt16LE(etiqueta.length, 22);

    cuerpos.push(Buffer.from('PK\x03\x04'), comun, etiqueta, datos);
    const final = Buffer.alloc(14);
    final.writeUInt32LE(posicion, 10);
    indice.push(Buffer.from('PK\x01\x02'), Buffer.from([20, 0]), comun, final, etiqueta);
    posicion += 30 + etiqueta.length + datos.length;
  }
  // El índice y el cierre: dónde empieza cada archivo, cuántos hay y cuánto ocupa la lista. Es lo primero
  // que consulta quien abre el zip.
  const tabla = Buffer.concat(indice);
  const cierre = Buffer.alloc(18);
  cierre.writeUInt16LE(entradas.length, 4);
  cierre.writeUInt16LE(entradas.length, 6);
  cierre.writeUInt32LE(tabla.length, 8);
  cierre.writeUInt32LE(posicion, 12);
  return Buffer.concat([...cuerpos, tabla, Buffer.from('PK\x05\x06'), cierre]);
}

// Prepara el .vsix completo: la ficha que VS Code exige para instalar, los tipos de archivo y el código de
// la extensión. El nombre y la versión salen de package.json.
function empaquetar() {
  const ficha = JSON.parse(fs.readFileSync(path.join(ORIGEN, 'package.json'), 'utf8'));
  const manifiesto = `<?xml version="1.0" encoding="utf-8"?>
<PackageManifest Version="2.0.0" xmlns="http://schemas.microsoft.com/developer/vsx-schema/2011">
  <Metadata>
    <Identity Language="en-US" Id="${ficha.name}" Version="${ficha.version}" Publisher="${ficha.publisher}"/>
    <DisplayName>${ficha.displayName}</DisplayName>
    <Description xml:space="preserve">${ficha.description}</Description>
    <Properties>
      <Property Id="Microsoft.VisualStudio.Code.Engine" Value="${ficha.engines.vscode}"/>
      <Property Id="Microsoft.VisualStudio.Code.ExtensionKind" Value="${ficha.extensionKind.join(',')}"/>
    </Properties>
  </Metadata>
  <Installation><InstallationTarget Id="Microsoft.VisualStudio.Code"/></Installation>
  <Dependencies/>
  <Assets>
    <Asset Type="Microsoft.VisualStudio.Code.Manifest" Path="extension/package.json" Addressable="true"/>
  </Assets>
</PackageManifest>`;
  // Le dice al instalador qué clase de contenido tiene cada extensión de archivo.
  const tipos = `<?xml version="1.0" encoding="utf-8"?>
<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension=".json" ContentType="application/json"/><Default Extension=".js" ContentType="application/javascript"/><Default Extension=".vsixmanifest" ContentType="text/xml"/></Types>`;
  return zip([
    ['extension.vsixmanifest', manifiesto],
    ['[Content_Types].xml', tipos],
    ...ARCHIVOS.map((a) => [`extension/${a}`, fs.readFileSync(path.join(ORIGEN, a), 'utf8')]),
  ]);
}

// Busca el programa «code». En Windows prueba primero la carpeta de instalación habitual, porque no siempre
// está en el PATH.
function comandoCode() {
  const habitual = path.join(process.env.LOCALAPPDATA ?? '', 'Programs', 'Microsoft VS Code', 'bin', 'code.cmd');
  return process.platform === 'win32' && fs.existsSync(habitual) ? `"${habitual}"` : 'code';
}

// Aquí empieza el programa. Con --solo-paquete guarda el .vsix y termina; sin opciones, lo instala.
const [opcion, destino] = process.argv.slice(2);
if (opcion === '--solo-paquete') {
  fs.writeFileSync(destino, empaquetar());
} else {
  // Usa una carpeta temporal nueva, que se borra siempre al final aunque la instalación falle.
  const carpeta = fs.mkdtempSync(path.join(os.tmpdir(), 'criatura-vsix-'));
  const paquete = path.join(carpeta, 'criatura.vsix');
  try {
    fs.writeFileSync(paquete, empaquetar());
    // Le pide a VS Code que instale el paquete, sustituyendo la versión anterior si la había.
    const { status } = spawnSync(`${comandoCode()} --install-extension "${paquete}" --force`, {
      shell: true, stdio: 'inherit', windowsHide: true,
    });
    if (status === 0) {
      console.log('Extensión instalada. En VS Code ejecuta "Developer: Reload Window" para activarla.');
    } else {
      console.error('No se pudo instalar. ¿Está VS Code instalado?');
      process.exitCode = 1;
    }
  } finally {
    fs.rmSync(carpeta, { recursive: true, force: true });
  }
}
