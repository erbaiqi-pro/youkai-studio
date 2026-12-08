/* Build-time only. Uses the Adobe compiler installed with ExtendScript Debugger. */
const fs = require('fs');
const path = require('path');
const [extension, source, destination] = process.argv.slice(2);
if (!extension || !source || !destination) throw new Error('Expected Adobe extension, source and output paths');
const core = require(path.join(extension, 'lib/esdebugger-core/win/x64/esdcorelibinterface.node'));
const init = core.esdInitialize('YOUKAI-build', process.pid);
if (init.status !== 0 && init.status !== 11) throw new Error('Adobe initialization failed: ' + init.status);
function inline(file) {
  return fs.readFileSync(file, 'utf8').replace(/^\uFEFF/, '').replace(/^#include\s+"([^"]+)"\s*$/gm,
    (_, relative) => inline(path.resolve(path.dirname(file), relative)));
}
const input = inline(path.resolve(source));
const result = core.esdCompileToJSXBin(input, path.resolve(source), path.dirname(path.resolve(source)));
core.esdCleanup();
if (result.status !== 0 || !result.output || !result.output.startsWith('@JSXBIN@')) {
  throw new Error('Adobe compilation failed: ' + JSON.stringify(result));
}
fs.mkdirSync(path.dirname(destination), {recursive: true});
fs.writeFileSync(destination, result.output, 'ascii');
console.log('JSXBIN compiled: ' + path.basename(destination) + ' (' + result.output.length + ' bytes)');
