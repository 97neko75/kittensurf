// Only evaluate the reviewed local expressions in js.txt.
import fs from 'node:fs';
const lines=fs.readFileSync(new URL('js.txt',import.meta.url),'utf8').trim().split(/\r?\n/);
const cases=lines.map(x=>[x,String(Function('return ('+x+')')())]);
fs.writeFileSync(new URL('js.json',import.meta.url),JSON.stringify(cases,null,1));
console.log(process.version,cases.length);
