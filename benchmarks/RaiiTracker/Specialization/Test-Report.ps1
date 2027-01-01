#requires -Version 7.2
# Optional smoke test for the offline HTML. Needs Node on PATH.
param([string]$Lab=$PSScriptRoot)
. "$Lab/Policies.ps1"
$ErrorActionPreference='Stop'
Push-Location $Lab
try{
@'
const fs=require('fs'),path="Results/";
const src=fs.readFileSync(path+'Report.html','utf8').split('<script>')[1].split('</script>')[0];
const elements={};global.document={getElementById:id=>elements[id]??={}};
try{eval(src+`
let n=0;
function check(){
  if(($('body').innerHTML.match(/<tr /g)||[]).length!==+process.argv[2]||/NaN|undefined/.test($('body').innerHTML))throw Error(view+' '+JSON.stringify(selected));
  n++;
}
for(const v of Object.keys(views)){
 openView(v);check();
 const groups=new Map(),indices=views[v][1].split(' ').map(k=>keys.indexOf(k));
 for(const row of rows){
   if(row.length!==keys.length) throw Error('Malformed '+v+' '+row);
   const id=indices.map(i=>row[i]).join('/');
   if(!groups.has(id))groups.set(id,new Set());
   groups.get(id).add(row[2]);
 }
 for(const [id,set] of groups)if(set.size!==+process.argv[2]||!set.has('B'))throw Error(v+' '+id);
 for(const gc of ['workstation','server'])for(const m of ['on','off','native']){
   choose('gc',gc);choose('mode',m);check();sortBy(3);check();
   if(v==='Grid'||v==='Api'){
     if(m==='on')choose('warm','Period3');check();if(m==='on'&&v==='Api'){choose('warm','Mismatch10');check();}
   }
   if(m==='on'&&(v==='Instructions'||v==='Evidence')){choose('warm','P16x1');check();}
   if(v==='Timings')for(const suite of ['pairs','writers','bench']){
    if(m==='native'&&suite==='bench')continue;choose('suite',suite);check();
   }
 }
}
console.log('Validated',n,'views and orderings');
`)}catch(e){console.log(e.stack.slice(0,340));process.exitCode=1}
'@ | node - ($policies.Count-1)
if($LASTEXITCODE){throw "Report validation failed"}
}finally{Pop-Location}
