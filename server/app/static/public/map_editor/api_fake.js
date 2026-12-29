// Offline test double. No token, map data or photos go to an API endpoint.
let fixture, showIssues=true
async function sample(file) {
  return (await fetch(new URL(file,import.meta.url))).json()
}
export async function kit() {
  fixture=await sample('fake.json')
  return fixture.kit
}
export const scan=async file=>JSON.parse(await file.text())
export function toggle() {showIssues=!showIssues}

// Interpret only JSON Schema keywords used by the two checked-in test schemas.
// No geometry checks or domain rules here. Production always calls /maps/validate.
export function matches(value,schema,root=schema) {
  const test=(v,s)=>matches(v,s,root)
  if(schema.$ref) return test(value,root.$defs[schema.$ref.split('/').at(-1)])
  if(schema.oneOf&&schema.oneOf.filter(s=>test(value,s)).length!==1) return false
  if(schema.enum&&!schema.enum.includes(value)) return false
  if(Object.hasOwn(schema,'const')&&schema.const!==value) return false
  const type=value===null?'null':Array.isArray(value)?'array':typeof value
  if(schema.type&&schema.type!==type&&!(schema.type==='integer'&&Number.isInteger(value))) return false
  if(schema.if&&test(value,schema.if)&&!test(value,schema.then)) return false
  if(type==='array') {
    if(value.length<schema.minItems||value.length>schema.maxItems) return false
    if(schema.items&&!value.every(v=>test(v,schema.items))) return false
  }
  if(type==='object') {
    if(schema.required?.some(k=>!Object.hasOwn(value,k))) return false
    for(const [k,v] of Object.entries(value)) {
      if(schema.propertyNames&&!test(k,schema.propertyNames)) return false
      const spec=Object.hasOwn(schema.properties??{},k)?schema.properties[k]:schema.additionalProperties
      if(spec===false||(spec&& !test(v,spec))) return false
    }
  }
  if(type==='number'&&(!Number.isFinite(value)||value<schema.minimum||value<=schema.exclusiveMinimum)) return false
  if(type==='string'&&(value.length<schema.minLength||schema.pattern&&!new RegExp(schema.pattern).test(value))) return false
  return true
}
function check(bundle) {
  const issues=[]
  for(const [name,value,path] of [['floor_map',bundle.floor_map,'$.floor_map'],['scenario',bundle.scenarios[0],'$.scenarios[0]']])
    if(!matches(value,fixture.schemas[name])) issues.push({path,code:'schema_invalid',level:'error',target:null,
      message_ko:(name==='floor_map'?'도면':'시나리오')+'의 필수 입력과 형식을 확인하세요.'})
  return {schema_version:fixture.kit.schema_version,ok:!issues.length,issues}
}
export async function validate(bundle) {
  return showIssues?sample('maps_validate.sample.json'):check(bundle)
}
const store=new Map()
export const list=async()=>Array.from(store,([floor_map_id,rows])=>({
  floor_map_id,name:rows.at(-1).bundle.name,latest_version:rows.length
}))
export const versions=async id=>store.get(id).map(({bundle})=>({version:bundle.floor_map.version}))
const row=(id,v)=>store.get(id).at(v==='latest'?-1:Number(v)-1)
export const get=async(id,v)=>structuredClone(row(id,v).bundle)
export const photo=async(id,v,name)=>row(id,v).photos[name]
export async function upload(input,photos) {
  const result=check(input)
  if(!result.ok) throw Object.assign(Error('검사 문제를 확인하세요.'),{status:422,issues:result.issues})
  const bundle=structuredClone(input),floor_map_id=bundle.floor_map.floor_map_id
  const rows=store.get(floor_map_id)??[]
  bundle.floor_map.version=rows.push({bundle,photos})
  store.set(floor_map_id,rows)
  return {schema_version:fixture.kit.schema_version,floor_map_id,version:rows.length}
}
