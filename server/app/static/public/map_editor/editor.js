import * as m from './model.js'
import * as g from './geom.js'
import {Plan,target} from './plan.js'

const fake=new URLSearchParams(location.search).get('fake')==='1'
const api=await import(fake?'./api_fake.js':'./api.js')
const $=selector=>document.querySelector(selector)
const message=t=>$('#message').textContent=t
const storage='fireDrill.mapEditor.v1'+(fake?'.fake':'')
const panel=$('#fields'),home=$('#home'),sources=$('#sources')
const tabs=['① 기준점','② 구역','③ 문','④ 배치','⑤ 시나리오','⑥ 검사·올리기']
const plan=new Plan($('#drawing'),(...args)=>guard(()=>onMap(...args)))
let kit,cfg,history,tab=1,selection='',mode='',points=[],lines=[],width,edgeType='door'
let preview=false
let timer,revision=0,problems=[],valid=false,busy=false,base=0,photos={},connected=false
const work=()=>history.work
const floor=()=>work().floor_map
const scenario=()=>work().scenarios[0]
const find=(fm,id)=>[...fm.zones,...fm.edges,...fm.objects,...fm.npcs].find(i=>i.id===id)
const selected=w=>find(w.floor_map,selection)
const draft=()=>work().editor_state?.draft??{...m.blank(),corners:['A','B'].map(id=>({id,pos:floor().anchors[id].pos}))}
const ids=()=>work().editor_state?.anchor_corners??{A:'A',B:'B'}
function network(ok) {
  connected=ok
  $('#net').textContent=fake?'시험 모드 · 브라우저에만 저장':(ok?'서버 연결됨':'서버 연결 끊김. 편집은 저장됩니다.')
}
async function guard(fn) {
  try {await fn()} catch(e) {
    if(e instanceof TypeError) message('요청이나 파일을 처리하지 못했습니다. 연결과 파일 형식을 확인하세요.')
    else message(e instanceof SyntaxError?'파일 형식이 올바르지 않습니다.':e.message)
  }
}
const shown=v=>typeof v==='number'?Number(v.toFixed(cfg.coord_decimals)):v
// "문 3층 복도 ↔ 2학년 1반". A second door between the same zones also shows its number.
function edgeName(e) {
  const zone=id=>find(floor(),id)?.name||id||'바깥'
  const pair=i=>[i.type,...[i.from,i.to].map(String).sort()].join()
  const twin=floor().edges.some(i=>i!==e&&i.id!==e.id&&pair(i)===pair(e))
  return m.edges[e.type]+' '+zone(e.from)+' ↔ '+zone(e.to)+(twin?' #'+e.id.split('_').at(-1):'')
}
function el(parent,tag,label) {
  const node=document.createElement(tag)
  if(label!=null) node.textContent=label
  parent.append(node)
  return node
}
function button(label,fn,parent=panel,disabled=false) {
  const b=el(parent,'button',label)
  b.disabled=disabled
  b.onclick=()=>guard(fn)
  return b
}
function field(label,value,change,options,parent=panel) {
  const row=el(parent,'label',label)
  const input=el(row,options?'select':'input')
  if(options) for(const [k,v] of Object.entries(options)) el(input,'option',v).value=k
  else if(typeof value==='boolean') {input.type='checkbox';input.checked=value}
  else if(typeof value==='number') {input.type='number';input.step='any'}
  input.value=shown(value)??''
  input.onchange=()=>guard(()=>{
    if(input.type==='number'&&!input.value) {input.value=shown(value);return}
    change(options?input.value:input.type==='checkbox'?input.checked:input.type==='number'?input.valueAsNumber:input.value)
  })
  return input
}
function file(label,accept,fn,parent=panel) {
  const input=document.createElement('input')
  input.type='file'
  input.accept=accept
  input.onchange=()=>guard(()=>input.files.length&&fn(input.files[0]))
  button(label,()=>input.click(),parent)
}
function coords(label,values,change) {
  const row=el(panel,'div')
  row.className='row'
  el(row,'span',label)
  values.forEach((value,i)=>{
    const input=el(row,'input')
    input.type='number'
    input.step='any'
    input.value=shown(value)
    input.title=label+' '+(values.length===3?'XYZ':'XZ')[i]+' (m)'
    input.setAttribute('aria-label',input.title)
    input.onchange=()=>guard(()=>{
      if(!input.value) {input.value=shown(value);return}
      const p=values.slice()
      p[i]=input.valueAsNumber
      change(p)
    })
  })
}
const heading=t=>el(panel,'h2',t)
const note=t=>el(panel,'small',t)
function reset() {mode='';points=[];lines=[];preview=false}
function choose(id) {
  reset()
  selection=id||''
  if(id?.startsWith('z_')) tab=1
  else if(id?.startsWith('e_')) tab=2
  else if(id?.startsWith('c_')||['A','B'].includes(id)) tab=0
  else if(id&&!id.startsWith('w_')) tab=3
  render()
}
function tool(key,text) {
  button(text,()=>{reset();mode=key;render()}).classList.toggle('active',mode===key)
}
function edit(fn) {
  if(busy) return
  try {history.edit(fn)} catch(e) {render();throw e}
  reset()
  changed()
}
function serialized(includePhotos=true) {
  const used=includePhotos?Object.fromEntries(work().files.map(name=>[name,photos[name]])):{}
  return JSON.stringify({work:work(),base,photos:used})
}
function save() {
  try {
    localStorage.setItem(storage,serialized())
    $('#saved').textContent='자동 저장됨'
  } catch {
    try {
      localStorage.setItem(storage,serialized(false))
      $('#saved').textContent='사진 제외 저장 · 작업 파일을 내려받으세요.'
    } catch {$('#saved').textContent='저장 공간 부족 · 작업 파일을 내려받으세요.'}
  }
}
function begin(w,v=0,images={}) {
  if(!w?.floor_map?.zones||!w.scenarios?.[0]?.fire||!Array.isArray(w.files)||!w.floor_map.anchors?.A||!w.floor_map.anchors?.B)
    throw Error('맵 작업 파일을 확인하세요.')
  history=new m.History(w,kit)
  base=v
  photos=images
  tab=w.floor_map.zones.length?0:1
  selection=''
  reset()
  home.hidden=true
  changed()
  plan.fit()
  message(tab===1?'사각형 치수를 넣거나 꼭짓점을 차례로 누르세요.':'모서리를 골라 기준점을 지정하세요.')
}
function changed() {
  save()
  clearTimeout(timer)
  revision++
  valid=false
  problems=[]
  render()
  try {
    if(work().editor_state) m.basis(work(),kit)
    $('#summary').textContent='검사 대기'
    timer=setTimeout(()=>validate(revision),cfg.validate_debounce_ms)
  } catch(e) {$('#summary').textContent=e.message}
}
async function validate(ticket) {
  if(ticket!==revision||busy) return
  valid=false
  $('#summary').textContent='검사 중'
  uploadEnabled()
  try {
    const result=await api.validate(m.exportBundle(work(),kit))
    if(ticket!==revision) return
    network(true)
    valid=result.ok
    problems=result.issues
    showIssues()
    draw()
  } catch(e) {
    if(ticket!==revision) return
    if(e.status) message(e.message)
    else {
      network(false)
      timer=setTimeout(()=>validate(ticket),cfg.validate_debounce_ms)
    }
    $('#summary').textContent='검사 실패'
  }
  uploadEnabled()
}
function uploadEnabled() {
  const b=$('#upload')
  if(b) b.disabled=busy||!valid||!connected||problems.some(i=>i.level==='error')
}
function notices() {
  const result=draft().notes.map(i=>({...i,level:i.code==='disconnected_rooms'?'error':'warn',message_ko:'변환 알림 · '+i.message_ko}))
  for(const z of floor().zones) if(z.type==='corridor'&&g.sides(z.polygon).some(([a,b])=>g.dist(a,b)>cfg.corridor_split_len_m))
    result.push({level:'warn',target:z.id,message_ko:z.name+' · 긴 복도입니다. 나누기를 권합니다.'})
  for(const c of draft().corners) if(Object.values(ids()).includes(c.id)) {
    let angle=c.angle_deg
    if(angle==null&&draft().source.scanner==='manual') {
      const poly=draft().zones.find(z=>z.id===c.zone)?.polygon
      const p=g.flat(c.pos),i=poly?.findIndex(q=>String(q)===String(p))
      if(i>=0) {
        const a=g.sub(poly.at(i-1),p),b=g.sub(poly[(i+1)%poly.length],p)
        angle=Math.atan2(Math.abs(g.dot(g.normal(a),b)),g.dot(a,b))*180/Math.PI
      }
    }
    if(angle!=null&&(angle<cfg.corner_angle_min_deg||angle>cfg.corner_angle_max_deg))
      result.push({level:'warn',target:c.id,message_ko:'현장에서 짚기 어려운 모서리입니다.'})
  }
  return result
}
function showIssues() {
  const list=$('#issues'),all=[...problems,...notices()].filter((i,n,a)=>n===a.findIndex(j=>j.message_ko===i.message_ko&&j.target===i.target))
  list.replaceChildren()
  const count=all.filter(i=>i.level==='error').length
  $('#summary').textContent=(valid||problems.length?'검사 결과':'검사 대기')+' · 오류 '+count+' · 주의 '+(all.length-count)
  for(const i of all) {
    const id=target(i,floor())
    const b=button(i.message_ko,()=>{if(id){choose(id);plan.jump(id)}},list)
    b.className=i.level
    if(i.path||i.code) {
      const details=el(list,'details')
      el(details,'summary','자세히')
      el(details,'small',[i.path,i.code].filter(Boolean).join(' · '))
    }
  }
}
async function upload() {
  if(!valid||busy||!connected) return
  busy=true
  document.querySelector('main').inert=true
  $('header').inert=true
  const b=m.exportBundle(work(),kit),fm=b.floor_map,id=fm.floor_map_id
  const latest=async()=> (await api.list()).find(i=>i.floor_map_id===id)?.latest_version??0
  let sent=false
  try {
    const v=await latest()
    if(v>base&&!confirm('다른 곳에서 v'+v+'가 올라왔습니다. 그래도 새 버전으로 올릴까요?')) return
    fm.version=1
    fm.created_at=new Date().toISOString()
    const files={}
    for(const name of b.files) {
      const data=photos[name]
      if(!/^data:image\/(jpeg|png);base64,/.test(data)) throw Error('사진을 다시 선택하세요. '+name)
      files[name]=await (await fetch(data)).blob()
    }
    sent=true
    const result=await api.upload(b,files)
    base=result.version
    save()
    message(result.floor_map_id+' v'+base+(fake?'로 시험 저장했습니다.':'로 올렸습니다.'))
  } catch(e) {
    if(e.issues) {problems=e.issues;valid=false}
    if(e.status||!(e instanceof TypeError)) message(e.message)
    else {
      network(false)
      valid=false
      const msg=sent?'올렸는지 확인하지 못했습니다.':'서버 연결이 끊겼습니다.'
      message(msg)
      try {message(msg+' 현재 최신 버전은 v'+await latest()+'입니다.')} catch {}
      timer=setTimeout(()=>validate(revision),cfg.validate_debounce_ms)
    }
  } finally {
    busy=false
    document.querySelector('main').inert=false
    $('header').inert=false
    render()
  }
}
function dataURL(blob) {
  return new Promise((resolve,reject)=>{
    const r=new FileReader()
    r.onload=()=>resolve(r.result)
    r.onerror=()=>reject(Error('사진을 읽지 못했습니다.'))
    r.readAsDataURL(blob)
  })
}
async function serverOpen(id,v) {
  const b=await api.get(id,v),images={}
  for(const name of b.files) images[name]=await dataURL(await api.photo(id,b.floor_map.version,name))
  begin(m.reopen(b,kit),b.floor_map.version,images)
}
async function serverList() {
  const maps=await api.list()
  sources.replaceChildren()
  button('돌아가기',start,sources)
  if(!maps.length) el(sources,'span','저장된 맵이 없습니다.')
  for(const row of maps) button(row.name+' · v'+row.latest_version,async()=>{
    const id=row.floor_map_id,versions=await api.versions(id)
    sources.replaceChildren()
    button('목록으로',serverList,sources)
    for(const item of versions) button(row.name+' · v'+item.version,()=>serverOpen(id,item.version),sources)
  },sources)
}
function start() {
  home.hidden=false
  sources.replaceChildren()
  if(history) button('현재 작업으로 돌아가기',()=>home.hidden=true,sources)
  button('새로 그리기',()=>begin(m.create(kit)),sources)
  file('초안 파일 열기','.json',async f=>begin(m.create(kit,JSON.parse(await f.text()))),sources)
  file('스캔 파일 열기','*',async f=>{
    if(f.size>kit.settings.maps.max_scan_bytes) throw Error('스캔 파일 크기 제한을 넘었습니다.')
    begin(m.create(kit,await api.scan(f)))
  },sources)
  button('서버의 맵 열기',serverList,sources)
  function restore(data) {
    if(data.work) begin(data.work,data.base,data.photos)
    else if(data.autoEvents!=null||data.floor_map?.anchors?.baseline_m===0) begin(data)
    else begin(m.reopen(data,kit),data.floor_map.version)
  }
  file('작업 파일 또는 묶음 열기','.json',async f=>restore(JSON.parse(await f.text())),sources)
  button('이어서 고치기',()=>{
    const data=localStorage.getItem(storage)
    if(!data) throw Error('자동 저장된 작업이 없습니다.')
    restore(JSON.parse(data))
  },sources)
}

function guides() {
  heading('정렬 기준점')
  if(!work().editor_state) note('스캔 정보가 없어 기준점을 바꿀 수 없습니다.')
  else note('도면의 모서리 점을 누르세요. A에서 B를 향한 방향이 건물의 +Z입니다.')
  try {
    const f=work().editor_state?m.basis(work(),kit):null
    note('A·B 거리 '+(f?f.round(f.L):floor().anchors.baseline_m)+' m')
    if(f) note('건물 좌표 미리보기 · B (0, 0, '+f.round(f.L)+')')
  } catch(e) {note(e.message)}
  for(const k of ['A','B']) {
    const a=floor().anchors[k]
    heading(k+' · '+(ids()[k]?'지정됨':'미선택'))
    if(work().editor_state) tool(k,k+' 다시 고르기')
    field('안내 설명',a.note,v=>edit(w=>w.floor_map.anchors[k].note=v))
    const setPhoto=name=>edit(w=>{
      const anchors=w.floor_map.anchors
      anchors[k].photo=name
      w.files=[...new Set([anchors.A.photo,anchors.B.photo].filter(Boolean))]
    })
    file('안내 사진 선택','image/jpeg,image/png',async f=>{
      const limit=kit.settings.maps.max_file_bytes
      if(!['image/jpeg','image/png'].includes(f.type)||f.size>limit)
        throw Error('사진은 jpg·png, '+limit/1024/1024+'MB 이하만 가능합니다.')
      const name=k.toLowerCase()+'_'+Date.now()+(f.type==='image/png'?'.png':'.jpg')
      photos[name]=await dataURL(f)
      setPhoto(name)
    })
    if(a.photo) {
      button('사진 삭제',()=>setPhoto(null))
      note(a.photo)
      if(/^data:image\/(jpeg|png);base64,/.test(photos[a.photo])) {
        const img=el(panel,'img')
        img.alt=k+' 안내 사진'
        img.width=140
        img.src=photos[a.photo]
      }
    }
  }
}
function removeSelected() {
  if(!selection||!history||busy||!home.hidden||preview) return
  if(!find(floor(),selection)&&!['spawn','fire'].includes(selection)) return
  if(!confirm(selection.startsWith('z_')?'이 구역과 연결된 문·통로, 안의 기물·사람·불·출발점을 함께 지울까요?':'선택한 항목을 지울까요?')) return
  edit(w=>m.remove(w,selection))
  choose('')
}
function zoneFields() {
  heading('구역 그리기')
  tool('polygon','다각형')
  if(mode==='polygon') button('그리기 완료',()=>finishPolygon())
  tool('rectangle','두 점으로 사각형')
  const rect=[0,0,null,null]
  const details=el(panel,'details')
  el(details,'summary','치수로 사각형 만들기')
  ;['왼쪽 X (m)','아래 Z (m)','가로 (m)','세로 (m)'].forEach((t,i)=>{
    const input=field(t,rect[i]??'',v=>rect[i]=Number(v),null,details)
    input.type='number'
    input.step='any'
  })
  button('사각형 추가',()=>{
    if(!(rect[2]>0&&rect[3]>0)) throw Error('가로와 세로를 입력하세요.')
    edit(w=>selection=m.zone(w,kit,g.rectangle(...rect)).id)
  },details)
  const z=selected(work())
  if(!z?.polygon) {note('구역을 누르면 치수와 이름을 고칠 수 있습니다.');return}
  heading(z.name||'구역 속성')
  field('이름',z.name,v=>edit(w=>selected(w).name=v))
  field('종류',z.type,v=>edit(w=>selected(w).type=v),m.zones)
  field('천장 높이 (m)',z.ceiling_h,v=>edit(w=>{
    if(!(v>0)) throw Error('천장 높이는 양수여야 합니다.')
    selected(w).ceiling_h=v
  }))
  const poly=z.polygon
  if(poly.length===4&&new Set(poly.map(p=>p[0])).size===2&&new Set(poly.map(p=>p[1])).size===2) {
    const xs=poly.map(p=>p[0]),zs=poly.map(p=>p[1])
    const a=Math.min(...xs),b=Math.min(...zs),params=[a,b,Math.max(...xs)-a,Math.max(...zs)-b]
    ;['왼쪽 X (m)','아래 Z (m)','가로 (m)','세로 (m)'].forEach((label,i)=>field(label,params[i],v=>edit(w=>{
      params[i]=v
      if(params[2]<=0||params[3]<=0) throw Error('가로와 세로는 양수여야 합니다.')
      selected(w).polygon=g.rectangle(...params)
    })))
  }
  tool('merge','합치기')
  tool('cut','나누기')
  button('자동 나누기',()=>{
    lines=g.proposals(z,floor().edges,cfg)
    if(!lines.length) throw Error('나눌 긴 변이 없습니다.')
    mode='auto'
    render()
  })
  if(mode==='auto') {
    note('선을 끌어 위치를 조정한 뒤 확인하세요.')
    button('나누기 확인',()=>edit(w=>{
      const parts=[selected(w)]
      for(const [a,b] of lines) {
        const part=parts.find(z=>{
          try {g.cut(z.polygon,a,b);return true} catch {return false}
        })
        if(!part) throw Error('자르는 선을 구역 안으로 옮기세요.')
        parts.push(m.split(w,kit,part,a,b))
      }
    }))
  }
  button('구역 지우기',removeSelected)
  note('꼭짓점 X · Z (m)')
  poly.forEach((p,i)=>coords('점 '+(i+1),p,q=>vertex(i,q)))
}
function vertex(i,p) {
  edit(w=>{
    const z=selected(w)
    z.polygon[i]=p
    z.polygon=g.positive(z.polygon)
  })
}
function edgeFields() {
  heading('벽에 문·통로 놓기')
  field('새 종류',edgeType,v=>edgeType=v,m.edges)
  const input=field('폭 (m)',width??'',v=>width=Number(v))
  input.type='number'
  input.step='any'
  tool('edge','벽 선택')
  const e=selected(work())
  const namesByEdge=Object.fromEntries(floor().edges.map(i=>[i.id,edgeName(i)]))
  if(floor().edges.length) field('기존 항목',e?.id??'',choose,{'':'선택',...namesByEdge})
  if(!e?.jamb_left) return
  const names=Object.fromEntries(floor().zones.map(z=>[z.id,z.name||z.id]))
  heading(edgeName(e))
  const update=(k,v)=>edit(w=>selected(w)[k]=v)
  field('종류',e.type,v=>edit(w=>{
    const item=selected(w)
    item.type=v
    if(v==='door') {
      item.top_y??=item.jamb_left[1]+cfg.default_door_h_m
      item.handle??=null
      item.door_open??=false
    } else {
      delete item.door_open
      delete item.handle
      item.side_from_handle=null
    }
  }),m.edges)
  field('앞 구역',e.from,v=>update('from',v),names)
  field('뒤 구역',e.to,v=>update('to',v||null),{'':'바깥',...names})
  if(!e.to) button('출구 만들기',()=>edit(w=>m.exitZone(w,kit,selected(w))))
  field('폭 (m)',g.dist(g.flat(e.jamb_left),g.flat(e.jamb_right)),v=>edit(w=>{
    if(!(v>0)) throw Error('폭을 입력하세요.')
    const item=selected(w),c=m.center(item)
    const dir=g.unit(g.sub(g.flat(item.jamb_right),g.flat(item.jamb_left)))
    const left=item.handle&&g.dist(g.flat(item.handle),g.flat(item.jamb_left))<g.dist(g.flat(item.handle),g.flat(item.jamb_right))
    item.jamb_left=g.lift(g.add(c,dir,-v/2),item.jamb_left[1])
    item.jamb_right=g.lift(g.add(c,dir,v/2),item.jamb_right[1])
    if(item.handle) m.handle(item,kit,left)
  }))
  if(e.type==='door') {
    field('처음에 열림',e.door_open,v=>update('door_open',v))
    field('위 높이 Y (m)',e.top_y,v=>update('top_y',v))
    for(const left of [true,false]) button(left?'왼쪽 문틀 쪽':'오른쪽 문틀 쪽',()=>edit(w=>m.handle(selected(w),kit,left)))
    field('손잡이 면',e.side_from_handle,v=>update('side_from_handle',v||null),
      {'':'양쪽',...Object.fromEntries([e.from,e.to].filter(Boolean).map(id=>[id,names[id]]))})
  }
  note('좌표 X · Y · Z (m)')
  for(const [key,label] of Object.entries({jamb_left:'왼쪽 문틀',jamb_right:'오른쪽 문틀',handle:'손잡이'}))
    if(e[key]) coords(label,e[key],p=>update(key,p))
  tool('combine','하나로 합치기')
  button('지우기',removeSelected)
  if(mode==='combine') {
    const others=floor().edges.filter(i=>i.id!==e.id)
    field('합쳐서 없앨 항목','',id=>{if(id) edit(w=>m.remove(w,id))},
      {'':'선택',...Object.fromEntries(others.map(i=>[i.id,edgeName(i)]))})
  }
}
function placement() {
  heading('구역 안에 배치')
  tool('spawn','출발점')
  tool('fire','불')
  for(const n of kit.scenario_template.npcs) tool(n.id,n.name)
  for(const [kind,label] of Object.entries(m.kinds)) tool(kind,label)
  const item=selection==='spawn'?scenario().player_spawn:selection==='fire'?floor().fire:selected(work())
  if(!item?.pos) return
  heading('위치 X · Y · Z (m)')
  coords('위치',item.pos,p=>moveItem(selection,g.flat(p),p[1]))
  if(selection==='spawn') field('방향 (도)',item.yaw,v=>edit(w=>{
    const s=w.scenarios[0]
    s.player_spawn.yaw=v
    if(s.retry_spawn) s.retry_spawn.yaw=v
  }))
  if(item.kind) field('이동 가능',item.movable,v=>edit(w=>selected(w).movable=v))
  button('지우기',removeSelected)
}
function moveItem(id,p,y) {
  edit(w=>{
    const item=find(w.floor_map,id)
    const prior=item??(id==='fire'?w.floor_map.fire:w.scenarios[0].player_spawn)
    if(y!=null) prior.pos[1]=y
    m.place(w,kit,item?.kind??id,p,undefined,prior)
  })
}
function scenarioFields() {
  const s=scenario(),fm=floor()
  const set=fn=>edit(w=>fn(w.scenarios[0],w))
  field('영문 이름 s_',s.id.slice(2),v=>set(s=>s.id='s_'+v))
  field('표시 이름',s.title??'',v=>set(s=>{if(v)s.title=v;else delete s.title}))
  field('제한 시간 (초)',s.timeout_s,v=>set(s=>s.timeout_s=v))
  field('발화 (초)',s.fire.fire_at_s,v=>set(s=>s.fire.fire_at_s=v))
  field('재시도 발화 (초)',s.fire.retry_fire_at_s??s.fire.fire_at_s,v=>set(s=>s.fire.retry_fire_at_s=v))
  field('조명',s.lighting?.mode,v=>set(s=>{
    if(v) s.lighting={...s.lighting,mode:v}
    else delete s.lighting
  }),{'':'폰 설정',day:'낮',night:'밤'})
  if(s.lighting) {
    const light=field('카메라 밝기',s.lighting.camera_brightness??'',v=>set(s=>s.lighting.camera_brightness=Number(v)))
    light.type='number'
    light.step='any'
  }
  heading('문과 통로')
  const doors={}
  for(const e of fm.edges) {
    const label=edgeName(e)
    if(e.type==='door') {
      doors[e.id]=label
      field(label,String(s.initial_doors[e.id]??''),v=>set(s=>{
        if(v) s.initial_doors[e.id]=v==='true'
        else delete s.initial_doors[e.id]
      }),{'':'맵 기본값',true:'열림',false:'닫힘'})
    }
    field(label+' 차단',s.blocked_edges.includes(e.id),v=>set(s=>{
      s.blocked_edges=v?[...s.blocked_edges,e.id]:s.blocked_edges.filter(id=>id!==e.id)
    }))
  }
  heading('문 사건')
  const events=fn=>set((s,w)=>{w.autoEvents=false;fn(s.door_events??=[])})
  for(const [i,ev] of (s.door_events??[]).entries()) {
    field('문',ev.edge,v=>events(a=>a[i].edge=v),doors)
    field('시각 (초)',ev.at_s,v=>events(a=>a[i].at_s=v))
    field('동작',ev.action,v=>events(a=>a[i].action=v),{burst_open:'갑자기 열기',open:'열기',close:'닫기'})
    button('문 사건 삭제',()=>events(a=>a.splice(i,1)))
  }
  if(Object.keys(doors).length) button('문 사건 추가',()=>events(a=>a.push({edge:Object.keys(doors)[0],at_s:0,action:'open'})))
  button('발화 구역 기본값 복원',()=>edit(w=>w.autoEvents=true))
  heading('단서')
  s.cues.forEach((cue,i)=>{
    field('종류',cue.cue,v=>set(s=>s.cues[i].cue=v),{sound:'소리',smell:'냄새',alarm:'경보'})
    field('시각 (초)',cue.at_s,v=>set(s=>s.cues[i].at_s=v))
    button('단서 삭제',()=>set(s=>s.cues.splice(i,1)))
  })
  button('단서 추가',()=>set(s=>s.cues.push({cue:'sound',at_s:0})))
}
function metadata() {
  field('건물·층 이름',work().name,v=>edit(w=>w.name=v))
  field('건물 영문 이름',floor().building_id,v=>edit(w=>{
    if(!/^[a-z0-9_]*$/.test(v)) throw Error('건물 영문 이름은 영문 소문자·숫자·밑줄만 사용하세요.')
    const fm=w.floor_map
    if(!base&&fm.floor_map_id==='fm_'+fm.building_id+'_1f') fm.floor_map_id='fm_'+v+'_1f'
    fm.building_id=v
  })).disabled=!!base
  field('맵 식별자',floor().floor_map_id,v=>edit(w=>w.floor_map.floor_map_id=v)).disabled=!!base
}
function publish() {
  heading('저장할 층')
  metadata()
  note('건물과 맵 식별자에는 영문 소문자·숫자·밑줄을 씁니다.')
  button(preview?'스캔 도면으로 돌아가기':'건물 좌표 미리보기',()=>{
    if(!preview&&work().editor_state) m.basis(work(),kit)
    preview=!preview
    render()
    plan.fit()
  })
  if(fake) button('예시 문제 표시 전환',()=>{api.toggle();changed()})
  button('다시 검사',changed)
  button(fake?'시험 저장':'서버에 올리기',upload).id='upload'
  uploadEnabled()
}

function draw() {
  const view=preview?m.exportBundle(work(),kit):work()
  const overlay=preview?structuredClone(draft()):draft()
  if(preview&&work().editor_state) {
    const f=m.basis(work(),kit)
    for(const item of [...overlay.corners,...overlay.hints]) item.pos=f.point(item.pos)
    for(const wall of overlay.walls) {
      wall.a=f.point(wall.a)
      wall.b=f.point(wall.b)
    }
  }
  plan.draw({fm:view.floor_map,draft:overlay,scenario:view.scenarios[0],ids:ids(),tab,selected:selection,
    issues:[...problems,...notices()],points,lines,mode})
}
function render() {
  if(!history) return
  $('#title').textContent=(work().name||'이름 없는 층')+' · '+(base?'v'+base+' 편집 중':'초안')
  $('#undo').disabled=!history.past.length
  $('#redo').disabled=!history.future.length
  const nav=$('nav')
  nav.replaceChildren()
  tabs.forEach((name,i)=>button(name,()=>{
    reset()
    tab=i
    selection=''
    panel.scrollTop=0
    render()
  },nav).classList.toggle('active',i===tab))
  const offset=panel.scrollTop
  panel.replaceChildren()
  ;[guides,zoneFields,edgeFields,placement,scenarioFields,publish][tab]()
  panel.scrollTop=offset
  const hints={polygon:'꼭짓점을 찍고 첫 점을 다시 누르세요.',rectangle:'마주 보는 두 꼭짓점을 누르세요.',
    merge:'합칠 이웃 구역을 누르세요.',cut:'구역을 가로질러 끌거나 두 점을 누르세요.',auto:'선을 끌어 조정하고 확인하세요.',
    edge:'문 중심이 될 벽을 누르세요.',combine:'없앨 문·통로를 누르세요. 선택한 항목이 남습니다.',
    spawn:'출발점에서 바라볼 방향으로 끄세요.',A:'A로 쓸 점을 누르세요.',B:'B로 쓸 점을 누르세요.'}
  $('#hint').textContent=preview?'건물 좌표 · A가 원점, B가 +Z 방향':hints[mode]||(mode?'놓을 곳을 누르세요.':'빈 곳 끌기 · 화면 이동　휠 · 확대　Esc · 취소')
  showIssues()
  draw()
}
function finishPolygon() {
  edit(w=>selection=m.zone(w,kit,points).id)
}
function onMap(p,q,id,part,dragged) {
  if(!history||busy||!home.hidden) return
  if(preview) {
    if(id) {choose(id);plan.fit()}
    return
  }
  const d={...draft(),zones:floor().zones}
  if(mode==='polygon'||mode==='rectangle') {
    const r=g.snap(d,p,cfg.snap_m)
    if(mode==='polygon'&&points.length>=3&&g.dist(r,points[0])<=cfg.snap_m) return finishPolygon()
    points.push(r)
    if(mode==='rectangle'&&dragged) points.push(g.snap(d,q,cfg.snap_m))
    if(mode==='rectangle'&&points.length>=2) {
      const [[x,z],[a,b]]=points
      if(x===a||z===b) {
        points=points.slice(0,1)
        throw Error('마주 보는 꼭짓점을 선택하세요.')
      }
      points=g.rectangle(x,z,a-x,b-z)
      return finishPolygon()
    }
    return draw()
  }
  if(mode==='merge'||mode==='combine') {
    if(!id||selection===id) throw Error('다른 대상을 고르세요.')
    return edit(w=>{
      const other=find(w.floor_map,id)
      if(mode==='merge'&&other?.polygon) m.merge(w,selected(w),other)
      else if(mode==='combine'&&other?.jamb_left) m.remove(w,id)
      else throw Error('같은 종류의 대상을 고르세요.')
    })
  }
  if(mode==='cut') {
    const a=points[0]??p
    if(!points.length&&!dragged) {points=[p];return draw()}
    return edit(w=>m.split(w,kit,selected(w),a,dragged?q:p))
  }
  if(mode==='auto') {
    const distance=([a,b])=>Math.abs(g.dot(g.normal(g.unit(g.sub(b,a))),g.sub(p,a)))
    const line=lines.slice().sort((a,b)=>distance(a)-distance(b))[0]
    lines[lines.indexOf(line)]=line.map(r=>g.add(r,g.sub(q,p)))
    return draw()
  }
  if(mode==='edge') return edit(w=>selection=m.wallEdge(w,kit,p,width,edgeType).id)
  if(mode==='A'||mode==='B'||(!mode&&part==='corner'&&tab===0&&work().editor_state)) {
    const key=mode||(!ids().A?'A':'B')
    return edit(w=>m.anchor(w,kit,key,id))
  }
  if(mode) {
    const yaw=dragged?Math.atan2(q[0]-p[0],q[1]-p[1])*180/Math.PI:undefined
    return edit(w=>selection=m.place(w,kit,mode,p,yaw))
  }
  if(dragged&&part==='handle') return edit(w=>{
    const e=find(w.floor_map,id)
    e.handle=g.lift(q,e.handle[1])
  })
  if(dragged&&part==='move') return moveItem(id,q)
  if(dragged&&part?.startsWith('vertex')) {
    const others={...d,zones:d.zones.filter(z=>z.id!==id),corners:d.corners.filter(c=>c.zone!==id)}
    return vertex(Number(part.slice(6)),g.snap(others,q,cfg.snap_m))
  }
  if(id?.startsWith('w_')) id=d.walls.find(w=>w.id===id)?.zones[0]
  choose(id)
}
function travel(redo) {
  if(!history||busy||!home.hidden) return
  if(redo) history.redo()
  else history.undo()
  selection=''
  reset()
  changed()
}
$('#undo').onclick=()=>travel(false)
$('#redo').onclick=()=>travel(true)
$('#fit').onclick=()=>history&&plan.fit()
$('#open').onclick=()=>kit&&start()
$('#download').onclick=()=>{
  if(!history) return
  const a=document.createElement('a')
  a.href=URL.createObjectURL(new Blob([serialized()],{type:'application/json'}))
  a.download='층도면.work.json'
  a.click()
  setTimeout(()=>URL.revokeObjectURL(a.href))
}
document.addEventListener('keydown',e=>{
  if(e.target.matches('input,textarea,select,[contenteditable]')||busy||!history) return
  if(e.key==='Escape') {
    const wasPreview=preview
    home.hidden=true
    choose('')
    if(wasPreview) plan.fit()
  }
  else if(!home.hidden) return
  else if(e.ctrlKey&&e.key.toLowerCase()==='z') {e.preventDefault();travel(e.shiftKey)}
  else if(e.key==='Delete') removeSelected()
})
async function init() {
  try {
    kit=await api.kit()
    cfg=kit.settings.editor
    network(true)
    start()
  } catch(e) {
    network(false)
    message(e.status?e.message:'편집 설정을 받지 못했습니다. 다시 연결하세요.')
    if(!e.status) button('다시 연결',()=>{sources.replaceChildren();init()},sources)
  }
}
init()
