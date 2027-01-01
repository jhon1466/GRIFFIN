// Run with node --conditions=browser StoryControl.test.cjs <path to griffin tools>.
// Exercise the actual Solid component in memory. No native actions or player data.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const req = require('node:module').createRequire(path.resolve(process.argv[2], 'package.json'));
const ts = req('typescript');
const babel = req('@babel/core');
const solid = req('solid-js');
const {createRenderer} = req('solid-js/universal');
const source=fs.readFileSync(process.argv[3] || path.join(process.argv[2],'src/components/DarkovStoryControl.tsx'),'utf8');
const transpile=(code,mod)=>ts.transpileModule(code,{fileName:'Story.tsx',compilerOptions:{
  jsx:ts.JsxEmit.Preserve, target:ts.ScriptTarget.ES2022, module:mod
}}).outputText;
const jsx=transpile(source,ts.ModuleKind.ESNext);
const component=transpile(babel.transformSync(jsx,{babelrc:false,configFile:false,
  presets:[[req('babel-preset-solid'),{generate:'universal',moduleName:'control-test'}]]}).code,ts.ModuleKind.CommonJS);
const element=tag=>({tag,children:[],props:{}});
const runtime=createRenderer({
  createElement:element,createTextNode:value=>({...element('text'),value}),
  isTextNode:n=>n?.tag==='text',replaceText:(n,v)=>n.value=v,
  getParentNode:n=>n.parent,getFirstChild:n=>n.children[0],
  getNextSibling:n=>n.parent?.children[n.parent.children.indexOf(n)+1],
  insertNode(parent,n,ref) {
    if(n.parent){const a=n.parent.children; a.splice(a.indexOf(n),1);}
    n.parent=parent;
    if(ref)parent.children.splice(parent.children.indexOf(ref),0,n);else parent.children.push(n);
  },
  removeNode(parent,n){parent.children.splice(parent.children.indexOf(n),1); n.parent=null;},
  setProperty(n,k,value){n.props[k]=value;}
});
const bus=new Map();
const win={addEventListener:(k,v)=>bus.set(k,v),removeEventListener:(k,v)=>bus.delete(k)};
const pending=[],calls=[];
function invoke(topic,args) {
  assert.equal(topic,'darkov_story');
  calls.push(args);
  return new Promise((resolve,reject)=>pending.push({resolve,reject,args}));
}
const imports={'solid-js':solid,'control-test':runtime,'@tauri-apps/api/core':{invoke},
  'lucide-solid':Object.fromEntries(['Zap','Shield','Activity','EyeOff','Crosshair','Feather','RefreshCw'].map(n=>[n,()=>element(n)]))};
const result={};
new Function('require','exports','window',component)(key=>{assert(imports[key],key);return imports[key];},result,win);
const [data,setData]=solid.createSignal({language:'zh',local:true,connected:true,target:'',loadedUid:undefined});
const props=new Proxy({},{get:(_,k)=>data()[k]});
const set=delta=>setData({...data(),...delta});
let dispose;
const root=solid.createRoot(end=>{dispose=end;return result.default(props)});
const flat=n=>[n,...n.children.flatMap(flat)];
const label=n=>[n.value||'',...n.children.map(label)].join('');
const switches=()=>flat(root).filter(n=>n.props.role==='switch');
const click=i=>switches()[i].props.onClick();
const check=(i,on)=>assert.equal(String(switches()[i].props['aria-checked']),String(on));
let passed=0;
function pass(s){console.log('PASS',s);passed++}
const idle=()=>new Promise(done=>setImmediate(done));
function disabled(){
  assert.equal(switches().length,6);
  for(const s of switches())assert(s.props.disabled);
}
function read(uid){
  const job=pending.shift();
  assert.deepEqual(job?.args,{uid,flag:null,enabled:null});
  return job;
}
async function write(uid,index,enabled,value){
  const job=pending.shift();
  assert.deepEqual(job?.args,{uid,flag:1<<index,enabled});
  job.resolve(value);await idle();
}
(async()=>{
  await idle();
  disabled();
  for(const [i,v] of ['免伤','隐身','速杀','免换弹','无限体力','无负重'].entries())assert(label(switches()[i]).includes(v));
  assert(label(root).includes('关联目标账号'));pass('All six controls visible before linking a UID');
  set({target:'88'});click(0);disabled();
  set({loadedUid:89});disabled();click(1);assert.equal(calls.length,0);pass('Typed and mismatched UID cannot write');
  set({loadedUid:88});disabled();const old=read(88);set({target:'99',loadedUid:99});
  read(99).resolve(0);await idle();old.resolve(63);await idle();
  check(0,false);assert(label(root).includes('UID 99'));assert(!switches()[0].props.disabled);pass('Older UID response ignored');
  let mask=0;
  for (let v=1;v<=64;v++) {
    const next=(v%64)^((v%64)>>1);
    const index=Math.log2(mask^next);
    click(index);disabled();click(index);assert.equal(pending.length,1);
    await write(99,index,!!(next&(1<<index)),next);
    for(let i=0;i<6;i++)check(i,!!(next&(1<<i)));
    mask=next;
  }
  pass('64 states via single-switch transitions, other switches unchanged and duplicate requests suppressed');
  bus.get('focus')();const stale=read(99);click(3);await write(99,3,true,8);stale.resolve(4);await idle();
  check(3,true);check(2,false);pass('Focus refresh cannot overwrite a new click');
  click(5);const out=pending.shift();set({target:'88',loadedUid:88});
  read(88).resolve(2);await idle();out.resolve(40);await idle();check(1,true);check(3,false);check(5,false);pass('Late write acknowledgement cannot flip another UID');
  set({connected:false});disabled();click(1);bus.get('focus')();assert.equal(pending.length,0);pass('Disconnect immediately locks');
  set({connected:true,local:false});disabled();click(0);assert.equal(pending.length,0);pass('Remote address cannot change a local setting');
  set({local:true});read(88).reject(Error('offline'));await idle();disabled();assert(label(root).includes('同步失败'));pass('Failed read locks switches');
  bus.get('focus')();read(88).resolve(3);await idle();check(0,true);check(1,true);pass('Focus reads current UID');
  click(0);pending.shift().reject(Error('io'));await idle();disabled();pass('No false success on write failure');
  flat(root).find(n=>n.props.class==='dv-story-refresh').props.onClick();
  read(88).resolve(2);await idle();click(1);await write(88,1,false,0);check(1,false);pass('Retry after error');
  for(const language of ['en','ko','es','ja','zh']){set({language});assert.equal(switches().length,6);}
  assert.equal(pending.length,0);pass('Language changes keep all switches mounted');
  set({loadedUid:undefined});disabled();dispose();assert(!bus.has('focus'));pass('Cleanup');
  console.log('Total',passed);
})().catch(e=>{console.error(e);process.exitCode=1;});