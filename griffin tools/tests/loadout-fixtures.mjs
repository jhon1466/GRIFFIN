// Pipe the production request bodies to the isolated PostgreSQL smoke test.
import { buildSync } from 'esbuild';
import { fileURLToPath } from 'node:url';

const bundle = buildSync({
  stdin:{contents:"export * from './loadoutModel'; export * from './loadoutApi';",
    resolveDir:fileURLToPath(new URL('../src/components/',import.meta.url)), loader:'ts'},
  bundle:true, format:'esm', platform:'node', write:false,
});
const { supported, compatible, makeKit, bulkKits, batchPayload, singlePayload } =
  await import('data:text/javascript;base64,' + Buffer.from(bundle.outputFiles[0].contents).toString('base64'));
const source = {version:''};
const single = (doll, mode) => singlePayload(source, makeKit(compatible(doll)[0], doll, mode),
  'equip', {level:37,tier:3}, false, []);
const batch = (mode, maxParts) => batchPayload(source, bulkKits(mode,{}), {
  copies:1, refine:false, weaponLevel:false, ownedParts:false, parts:true, maxParts,
},[]);
console.log(JSON.stringify({
  single:single(supported.get(1027), 'community'),
  all:[...supported.values()].map(d => single(d, 'official')),
  batches:[batch('official', true), batch('community', false), batch('universal', true)],
}));
