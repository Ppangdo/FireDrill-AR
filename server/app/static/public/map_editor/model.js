import * as g from './geom.js'
import {doorsByBuilding} from './template_doors.js'

export const zones={room:'방',corridor:'복도',stair:'계단',elevator_lobby:'엘리베이터 홀',exit:'출구',refuge:'대피 공간',unknown:'미지정'}
export const edges={door:'문',opening:'열린 통로',stair:'계단'}
export const kinds={towel:'수건',extinguisher:'소화기',phone:'휴대폰',document:'서류',bag:'가방',alarm:'화재경보기',faucet:'수도꼭지',elevator_button:'엘리베이터 버튼'}
const copy=value=>structuredClone(value)
const byId=(items,id)=>items.find(x=>x.id===id)
const next=(items,prefix)=>prefix+(1+Math.max(0,...items.filter(i=>i.id.startsWith(prefix)).map(i=>Number(i.id.slice(prefix.length))||0)))
const clean=({floor_y,scan_ref,label_hint,confidence,...item})=>copy(item)
export const center=e=>g.mid(g.flat(e.jamb_left),g.flat(e.jamb_right))
export const zoneAt=(fm,p)=>fm.zones.find(z=>g.inside(z.polygon,p))
export const blank=()=>({schema_version:1,frame:'scan',source:{scanner:'manual',file:'',scanned_at:''},
  building_id:'',zones:[],edges:[],walls:[],corners:[],hints:[],notes:[],objects:[],npcs:[],fire:null,checks:[]})

export function create(kit,draft=blank()) {
  const {tutorial,tuning_targets,...s}=copy(kit.scenario_template)
  if(draft.frame!=='scan'||!draft.source||!Array.isArray(draft.corners))
    throw Error('스캔 좌표의 초안 파일을 선택하세요.')
  const building_id=draft.building_id
  Object.assign(s,{building_id,initial_doors:{},door_events:[],blocked_edges:[],npcs:[]})
  delete s.player_spawn
  delete s.retry_spawn
  s.fire.origin_zone=''
  const guide=()=>({note:'',photo:null,pos:[0,0,0]})
  const fm={schema_version:1,building_id,floor_map_id:'fm_'+building_id+'_1f',version:1,
    created_at:new Date().toISOString(),device:(draft.source.device||draft.source.scanner)+' via web-editor',
    anchors:{A:guide(),B:guide(),baseline_m:0},zones:draft.zones.map(clean),edges:draft.edges.map(clean),
    fire:null,objects:[],npcs:[],checks:[]}
  const work={schema_version:1,name:'',files:[],floor_map:fm,scenarios:[s],
    editor_state:{draft:copy(draft),anchor_corners:{}},autoEvents:true}
  const start=fm.zones.find(z=>z.spawn)
  if(start) for(const key of ['player_spawn','retry_spawn'])
    s[key]={pos:start.spawn.slice(),yaw:kit.scenario_template[key]?.yaw??kit.scenario_template.player_spawn.yaw}
  refresh(work,kit)
  return work
}
export function basis(w,kit) {
  const {draft,anchor_corners:ids}=w.editor_state
  const [a,b]=['A','B'].map(k=>byId(draft.corners,ids[k])?.pos)
  if(!a||!b) throw Error('A·B를 먼저 고르세요.')
  const min=kit.settings.alignment.min_baseline_m
  if(g.dist(g.flat(a),g.flat(b))<min) throw Error('A와 B가 너무 가깝습니다(최소 '+min+'m).')
  if(Math.abs(a[1]-b[1])>kit.settings.editor.anchor_level_tol_m) throw Error('A와 B의 바닥 높이가 다릅니다.')
  return g.frame(a,b,kit.settings.editor.coord_decimals)
}
export function anchor(w,kit,key,id) {
  const state=w.editor_state
  if(!state||!byId(state.draft.corners,id)) throw Error('모서리를 선택하세요.')
  const ids={...state.anchor_corners,[key]:id}
  if(ids.A&&ids.B) basis({editor_state:{...state,anchor_corners:ids}},kit)
  state.anchor_corners=ids
}
function transform(w,kit,inverse) {
  const f=basis(w,kit), fm=w.floor_map, s=w.scenarios[0]
  const point=p=>f.point(p,inverse)
  for(const z of fm.zones) {
    z.polygon=z.polygon.map(point)
    if(z.spawn) z.spawn=point(z.spawn)
  }
  for(const e of fm.edges) {
    for(const key of ['jamb_left','jamb_right','handle']) if(e[key]) e[key]=point(e[key])
    if(e.top_y!=null) e.top_y=inverse ? e.top_y+f.y : f.round(e.top_y-f.y)
  }
  for(const o of [...fm.objects,...fm.npcs,fm.fire]) if(o?.pos) o.pos=point(o.pos)
  for(const spawn of [s.player_spawn,s.retry_spawn]) if(spawn) {
    spawn.pos=point(spawn.pos)
    spawn.yaw=inverse ? spawn.yaw+f.angle : f.round(spawn.yaw-f.angle)
  }
  for(const n of s.npcs) n.spawn=point(n.spawn)
  if(!inverse) {
    fm.anchors.baseline_m=f.round(f.L)
    fm.anchors.A.pos=[0,0,0]
    fm.anchors.B.pos=[0,0,f.round(f.L)]
  }
}
export function exportBundle(work,kit) {
  const {schema_version,name,files,floor_map,scenarios,editor_state}=work
  const result=copy({schema_version,name,files,floor_map,scenarios})
  if(editor_state) {
    result.editor_state=copy(editor_state)
    transform(result,kit,false)
  }
  return result
}
export function reopen(bundle,kit) {
  const {schema_version,name,files,floor_map,scenarios,editor_state}=copy(bundle)
  const w={schema_version,name,files,floor_map,scenarios,autoEvents:false}
  if(editor_state?.draft?.corners && editor_state.anchor_corners) {
    w.editor_state=editor_state
    transform(w,kit,true)
  }
  return w
}

// Keep the original scan precision for unchanged items after an inverse transform.
function syncDraft(w,previous) {
  if(!w.editor_state) return
  const {draft:d,anchor_corners:ids}=w.editor_state, fm=w.floor_map
  d.building_id=fm.building_id
  const scan=id=>/^z_scan_[0-9]+$/.test(id)
  for(const key of ['zones','edges']) {
    const old=d[key]
    d[key]=fm[key].filter(i=>key==='zones' ? scan(i.id) :
      /^e_scan_[0-9]+$/.test(i.id)&&i.type!=='stair'&&scan(i.from)&&(!i.to||scan(i.to))&&
      (!i.side_from_handle||scan(i.side_from_handle))).map(i=>{
      const base=byId(old,i.id)
      if(base && previous && JSON.stringify(byId(previous.floor_map[key],i.id))===JSON.stringify(i)) return base
      const meta=key==='zones' ? {floor_y:base?.floor_y??0,scan_ref:base?.scan_ref??'',label_hint:base?.label_hint??null}
        : {scan_ref:base?.scan_ref??[i.id],confidence:base?.confidence??'high'}
      return {...copy(i),...meta}
    })
  }
  if(d.source.scanner!=='manual') return
  if(previous && JSON.stringify(previous.floor_map.zones.map(z=>[z.id,z.polygon]))===JSON.stringify(fm.zones.map(z=>[z.id,z.polygon]))) return
  const corners=[], old=d.corners
  for(const z of d.zones) for(const [index,p] of z.polygon.entries()) {
    const pos=g.lift(p,z.floor_y)
    if(corners.some(c=>String(c.pos)===String(pos))) continue
    // A rounded building vertex may invert a fraction away from its original scan corner.
    const priorPoint=previous?.editor_state?.draft.zones.find(i=>i.id===z.id)?.polygon[index]
    const previousPoint=previous?.floor_map.zones.find(i=>i.id===z.id)?.polygon[index]
    const unchanged=previousPoint && String(previousPoint)===String(p)
    const prior=old.find(c=>String(c.pos)===String(pos))??
      (unchanged&&priorPoint?old.find(c=>String(g.flat(c.pos))===String(priorPoint)):null)
    // A corner follows its vertex when only the numbers change, so A and B stay chosen.
    const moved=!prior&&priorPoint&&previous.floor_map.zones.find(i=>i.id===z.id).polygon.length===z.polygon.length&&
      !d.zones.some(i=>i.polygon.some(q=>String(q)===String(priorPoint)))&&
      old.find(c=>String(g.flat(c.pos))===String(priorPoint)&&!byId(corners,c.id))
    const id=(prior||moved)?.id??next([...old,...corners],'c_')
    if(!byId(corners,id)) corners.push({id,pos:prior?.pos??pos,zone:z.id})
  }
  d.corners=corners
  for(const k of ['A','B']) if(!byId(corners,ids[k])) delete ids[k]
}
export function refresh(w,kit,previous) {
  const fm=w.floor_map, s=w.scenarios[0]
  s.building_id=fm.building_id
  const doors=fm.edges.filter(e=>e.type==='door')
  if(previous && fm.checks.length) {
    const targets=new Set([...fm.zones,...fm.edges,...fm.objects].map(i=>i.id))
    fm.checks=fm.checks.filter(c=>targets.has(c.target))
  }
  if(w.autoEvents) {
    const fireDoors=fm.fire?doors.filter(e=>[e.from,e.to].includes(fm.fire.origin_zone)):[]
    const template=kit.scenario_template
    const graph=doorsByBuilding[template.building_id]
    s.door_events=(template.door_events??[])
      .filter(ev=>graph?.[ev.edge]?.includes(template.fire.origin_zone))
      .flatMap(ev=>fireDoors.map(e=>({...ev,edge:e.id})))
  } else if(s.door_events) s.door_events=s.door_events.filter(ev=>byId(doors,ev.edge))
  for(const id of Object.keys(s.initial_doors)) if(!byId(doors,id)) delete s.initial_doors[id]
  s.blocked_edges=s.blocked_edges.filter(id=>byId(fm.edges,id))
  syncDraft(w,previous)
}
export class History {
  constructor(work,kit) {
    this.work=work
    this.kit=kit
    this.past=[]
    this.future=[]
  }
  edit(fn) {
    const w=copy(this.work)
    fn(w)
    refresh(w,this.kit,this.work)
    this.past.push(this.work)
    this.future=[]
    this.work=w
  }
  undo() {
    if(this.past.length) {this.future.push(this.work); this.work=this.past.pop()}
  }
  redo() {
    if(this.future.length) {this.past.push(this.work); this.work=this.future.pop()}
  }
}

export function zone(w,kit,polygon,type='room') {
  const fm=w.floor_map,id=next(fm.zones,'z_scan_')
  if(polygon.length<3||!g.area(polygon)) throw Error('면적이 있는 구역을 그리세요.')
  const item={id,type,name:zones[type]+' '+id.split('_').at(-1),polygon:g.positive(copy(polygon)),ceiling_h:kit.settings.editor.default_ceiling_h_m}
  fm.zones.push(item)
  return item
}
export function connect(w,kit,from,to,a,b,type='opening',y=0) {
  const fm=w.floor_map
  const e={id:next(fm.edges,'e_scan_'),from,to,type,jamb_left:g.lift(a,y),jamb_right:g.lift(b,y),side_from_handle:null}
  if(type==='door') Object.assign(e,{top_y:y+kit.settings.editor.default_door_h_m,handle:null,door_open:false})
  fm.edges.push(e)
  return e
}
export function wallEdge(w,kit,p,width,type) {
  const fm=w.floor_map,d=w.editor_state?.draft
  const wall=g.nearest({...fm,walls:d?.walls??[]},p)
  if(!wall||wall.distance>kit.settings.editor.snap_m) throw Error('벽을 누르세요.')
  if(!(width>0)) throw Error('폭을 입력하세요.')
  const v=g.unit(g.sub(wall.b,wall.a)),n=g.normal(v)
  let [from,to]=[1,-1].map(sign=>zoneAt(fm,g.add(wall.q,n,sign*kit.settings.scan.zone_probe_m))?.id)
  if(!from) [from,to]=[to,from]
  if(!from) throw Error('구역과 닿은 벽을 누르세요.')
  const y=byId(d?.zones??[],from)?.floor_y??0
  return connect(w,kit,from,to??null,g.add(wall.q,v,-width/2),g.add(wall.q,v,width/2),type,y)
}
export function handle(e,kit,left) {
  const cfg=kit.settings.editor
  const [a,b]=left?[e.jamb_left,e.jamb_right]:[e.jamb_right,e.jamb_left]
  e.handle=g.lift(g.add(g.flat(a),g.unit(g.sub(g.flat(b),g.flat(a))),cfg.handle_inset_m),a[1]+cfg.handle_height_m)
}
export function exitZone(w,kit,e) {
  const a=g.flat(e.jamb_left),b=g.flat(e.jamb_right),n=g.normal(g.unit(g.sub(b,a)))
  const inward=g.inside(byId(w.floor_map.zones,e.from).polygon,g.add(center(e),n,kit.settings.scan.zone_probe_m))
  const depth=kit.settings.editor.exit_zone_depth_m*(inward?-1:1)
  const z=zone(w,kit,[a,b,g.add(b,n,depth),g.add(a,n,depth)],'exit')
  z.ceiling_h=byId(w.floor_map.zones,e.from).ceiling_h
  if(w.editor_state) w.editor_state.draft.zones.push({...copy(z),floor_y:e.jamb_left[1],scan_ref:'',label_hint:null})
  e.to=z.id
  return z
}

export function place(w,kit,kind,p,yaw,existing) {
  const fm=w.floor_map,s=w.scenarios[0],cfg=kit.settings.editor
  const z=zoneAt(fm,p)
  if(!z) throw Error('구역 안에만 놓을 수 있습니다.')
  const floor=byId(w.editor_state?.draft.zones??[],z.id)?.floor_y??0
  const pos=g.lift(p,existing?.pos?.[1]??floor)
  if(kind==='spawn') {
    fm.zones.forEach(i=>delete i.spawn)
    z.spawn=pos
    for(const key of ['player_spawn','retry_spawn'])
      s[key]={pos:pos.slice(),yaw:yaw??s[key]?.yaw??kit.scenario_template[key]?.yaw??kit.scenario_template.player_spawn.yaw}
    return kind
  }
  if(kind==='fire') {
    fm.fire={origin_zone:z.id,pos}
    s.fire.origin_zone=z.id
    return kind
  }
  if(kind.startsWith('npc_')) {
    const npc=byId(s.npcs,kind)??copy(byId(kit.scenario_template.npcs,kind))
    if(!byId(s.npcs,kind)) s.npcs.push(npc)
    Object.assign(npc,{home_zone:z.id,spawn:pos.slice()})
    const item=byId(fm.npcs,kind)??{id:kind}
    if(!byId(fm.npcs,kind)) fm.npcs.push(item)
    Object.assign(item,{pos,zone:z.id})
    return kind
  }
  const item=existing??{id:next(fm.objects,'o_'+kind+'_'),kind,movable:cfg.object_movable[kind]}
  if(!existing) {
    pos[1]+=cfg.object_default_y_m[kind]
    fm.objects.push(item)
  }
  Object.assign(item,{zone:z.id,pos})
  return item.id
}

function reassign(w,old,z,accept) {
  const fm=w.floor_map,s=w.scenarios[0]
  for(const e of fm.edges) if(accept(center(e))) {
    for(const k of ['from','to','side_from_handle']) if(e[k]===old.id) e[k]=z.id
  }
  for(const item of [...fm.objects,...fm.npcs]) if(item.zone===old.id&&accept(g.flat(item.pos))) {
    item.zone=z.id
    const npc=byId(s.npcs,item.id)
    if(npc) npc.home_zone=z.id
  }
  if(old.spawn&&accept(g.flat(old.spawn))) {z.spawn=old.spawn;delete old.spawn}
  if(fm.fire?.origin_zone===old.id&&accept(g.flat(fm.fire.pos??[]))) fm.fire.origin_zone=s.fire.origin_zone=z.id
}
export function split(w,kit,old,a,b) {
  const {halves,hits}=g.cut(old.polygon,a,b)
  const elevation=byId(w.editor_state?.draft.zones??[],old.id)?.floor_y??0
  old.polygon=halves[0]
  const z=zone(w,kit,halves[1],old.type)
  z.ceiling_h=old.ceiling_h
  if(w.editor_state) w.editor_state.draft.zones.push({...copy(z),floor_y:elevation,scan_ref:'',label_hint:null})
  const n=g.normal(g.sub(b,a))
  reassign(w,old,z,p=>g.dot(n,g.sub(p,a))<0)
  connect(w,kit,old.id,z.id,...hits,'opening',elevation)
  return z
}
export function merge(w,a,b) {
  const fm=w.floor_map
  a.polygon=g.union(a.polygon,b.polygon)
  fm.edges=fm.edges.filter(e=>!([e.from,e.to].includes(a.id)&&[e.from,e.to].includes(b.id)))
  reassign(w,b,a,()=>true)
  fm.zones=fm.zones.filter(z=>z!==b)
}
export function remove(w,id) {
  const fm=w.floor_map,s=w.scenarios[0]
  if(id==='spawn'||byId(fm.zones,id)?.spawn) {
    fm.zones.forEach(z=>delete z.spawn)
    delete s.player_spawn
    delete s.retry_spawn
  }
  if(id==='fire'||fm.fire?.origin_zone===id) {fm.fire=null;s.fire.origin_zone=''}
  fm.zones=fm.zones.filter(z=>z.id!==id)
  fm.edges=fm.edges.filter(e=>![e.id,e.from,e.to].includes(id))
  for(const key of ['objects','npcs']) fm[key]=fm[key].filter(i=>i.id!==id&&i.zone!==id)
  s.npcs=s.npcs.filter(n=>byId(fm.npcs,n.id))
}
