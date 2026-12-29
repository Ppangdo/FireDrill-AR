const colors={room:'#739cca',corridor:'#9ba7b5',stair:'#bf9d69',exit:'#16a34a',refuge:'#32b8ba',elevator_lobby:'#af91d1'}

export function project(points,margin,width,height) {
  const xs=points.map(p=>p[0]), zs=points.map(p=>p[1])
  const left=Math.min(...xs), right=Math.max(...xs)
  const bottom=Math.min(...zs), top=Math.max(...zs)
  const scale=Math.min(width/(right-left+2*margin),height/(top-bottom+2*margin))
  const unit=Number.isFinite(scale)?scale:1
  return ([x,z])=>[width/2+(x-(left+right)/2)*unit,height/2-(z-(top+bottom)/2)*unit]
}

export function splitPath(path,gap) {
  const parts=[]
  for (const point of path) {
    const last=parts.at(-1)
    if (!last || gap==null || point[0]-last.at(-1)[0]>gap) parts.push([point])
    else last.push(point)
  }
  return parts
}

export function nearest(path,t) {
  let lo=0,hi=path.length
  while (lo<hi) {
    const mid=Math.floor((lo+hi)/2)
    if (path[mid][0]<t) lo=mid+1
    else hi=mid
  }
  const a=path[lo-1],b=path[lo]
  return !a?b:!b || t-a[0]<=b[0]-t?a:b
}

export function position(path,t,gap) {
  const near=nearest(path,t)
  if (!near || near[0]===t || gap==null) return near
  const i=path.indexOf(near)
  const j=near[0]<t?i:i-1
  const a=path[j],b=path[j+1]
  if (!a || !b) return near
  if (b[0]-a[0]>gap) return null
  const f=(t-a[0])/(b[0]-a[0])
  return [t,a[1]+f*(b[1]-a[1]),a[2]+f*(b[2]-a[2]),near[3]]
}

function svg(parent,tag,attrs) {
  const node=document.createElementNS(document.getElementById('svg-root').namespaceURI,tag)
  for (const [k,v] of Object.entries(attrs)) node.setAttribute(k,v)
  parent.append(node)
  return node
}

function labels(plan,entries,side,el) {
  const left=side==='left', edge=left?108:392
  const sorted=entries.sort((a,b)=>a.y-b.y)
  const step=Math.min(18,360/entries.length)
  let last=0
  sorted.forEach(({x,y,text,color},i)=>{
    last=Math.min(Math.max(last+step,y),372-step*(entries.length-i-1))
    svg(plan,'polyline',{points:[[x,y],[edge,last],[edge+(left?-5:5),last]].map(p=>p.join(',')).join(' '),
      fill:'none',stroke:'var(--muted)','stroke-width':.8})
    const node=svg(plan,'text',{x:edge+(left?-8:8),y:last+4,'text-anchor':left?'end':'start',
      'font-size':Math.min(12,step*.8),fill:color||'var(--text)'})
    node.append(...el('span',{},text).childNodes)
    if (text.length>9) {
      node.setAttribute('textLength',97)
      node.setAttribute('lengthAdjust','spacingAndGlyphs')
    }
  })
}

export function drawMap(box,fm,data,options) {
  const {el,kind,gap,margin}=options
  const {path,evaluation,staff_inputs}=data
  const zones=fm?.zones||[]
  const points=zones.length?zones.flatMap(z=>z.polygon):path.map(p=>p.slice(1,3))
  if (!path.length) box.append(el('p',{},'경로 기록 없음'))
  if (!points.length || margin==null) return
  const xy=project(points,margin,280,380)
  const pixel=p=>{const [x,y]=xy(p); return [x+110,y]}
  const sample=p=>pixel([p[1],p[2]])
  const plan=svg(box,'svg',{viewBox:'0 0 500 380',class:'drawing',role:'img','aria-label':'훈련 구역과 이동 경로, 위쪽이 +Z'})
  const pattern=svg(plan,'pattern',{id:'weak',width:7,height:7,patternUnits:'userSpaceOnUse'})
  svg(pattern,'path',{d:'M0 7L7 0',stroke:'var(--warn)'})
  if (!fm) {
    const grid=svg(plan,'pattern',{id:'grid',width:20,height:20,patternUnits:'userSpaceOnUse'})
    svg(grid,'path',{d:'M0 20V0H20',fill:'none',stroke:'var(--line)'})
    svg(plan,'rect',{width:500,height:380,fill:'url(#grid)'})
  }
  const zoneLabels=[],objects=[]
  for (const z of zones) {
    const polygon=z.polygon.map(pixel)
    const points=polygon.map(p=>p.join(',')).join(' ')
    svg(plan,'polygon',{points,fill:colors[z.type]||'#999','fill-opacity':.2,stroke:'var(--muted)'})
    if (evaluation?.weak_zones.includes(z.id)) svg(plan,'polygon',{points,fill:'url(#weak)'})
    const fire=fm.fire?.origin_zone===z.id, exit=z.type==='exit'
    const center=i=>polygon.reduce((s,p)=>s+p[i],0)/polygon.length
    zoneLabels.push({x:center(0),y:center(1),text:(fire?'발화 · ':exit?'출구 · ':'')+z.name,
      color:fire?'var(--bad)':exit?'var(--ok)':null})
    if (fire) svg(plan,'circle',{cx:center(0),cy:center(1),r:5,fill:'var(--bad)'})
  }
  const xyz=([x,,z])=>pixel([x,z])
  for (const e of fm?.edges||[]) {
    const [x1,y1]=xyz(e.jamb_left),[x2,y2]=xyz(e.jamb_right)
    const closed=e.type==='door' && !e.door_open
    svg(plan,'line',{x1,y1,x2,y2,stroke:closed?'var(--text)':'var(--card)','stroke-width':closed?5:3})
  }
  for (const o of fm?.objects||[]) {
    const [x,y]=xyz(o.pos)
    svg(plan,'circle',{cx:x,cy:y,r:3,fill:'var(--text)'})
    objects.push({x,y,text:kind(o.kind)})
  }
  labels(plan,zoneLabels,'left',el)
  labels(plan,objects,'right',el)
  if (evaluation?.weak_zones.length) box.append(el('small',{},'빗금 · 취약 구역'))
  if (!path.length) return
  const start=path[0][0],end=path.at(-1)[0]
  for (const part of splitPath(path,gap)) {
    let prev
    for (const p of part) {
      const [x,y]=sample(p)
      const opacity=.35+.65*((p[0]-start)/(end-start||1))
      if (prev) svg(plan,'line',{x1:prev[0],y1:prev[1],x2:x,y2:y,stroke:'var(--accent)',
        'stroke-width':4,'stroke-linecap':'round',opacity})
      else svg(plan,'circle',{cx:x,cy:y,r:2,fill:'var(--accent)'})
      prev=[x,y]
    }
  }
  const [cx,cy]=sample(path[0]),[x,y]=sample(path.at(-1))
  svg(plan,'circle',{cx,cy,r:5,fill:'var(--ok)',stroke:'var(--card)'})
  svg(plan,'rect',{x:x-4,y:y-4,width:8,height:8,fill:'var(--bad)',stroke:'var(--card)'})
  for (const input of staff_inputs) {
    const [a,b]=sample(nearest(path,input.t))
    svg(plan,'path',{d:'M'+a+' '+(b-6)+'l6 6 -6 6 -6 -6Z',fill:'var(--warn)',stroke:'var(--card)'})
  }
  box.append(el('small',{},'● 출발　■ 끝',staff_inputs.length?'　◆ 대신 누르기':'','　옅은 선에서 짙은 선으로 이동'))
  const cursor=svg(plan,'circle',{r:8,fill:'none',stroke:'var(--accent)','stroke-width':3})
  replay(box,cursor,path,evaluation,sample,fm,options)
}

function replay(box,cursor,path,ev,sample,fm,{el,zoneName,speed,gap}) {
  const series=(ev?.timeline||[]).map(p=>[p.t,p.c_head])
  const end=Math.max(path.at(-1)[0],series.at(-1)?.[0]??0,ev?.elapsed_s??0)
  const slider=el('input',{type:'range',min:0,max:end,step:'any',value:0,'aria-label':'훈련 시각'})
  const output=el('output')
  const play=el('button',{disabled:!speed||!end},'재생')
  box.append(el('div',{class:'line noprint'},play,output),slider)
  let marker
  if (series.length && end) {
    const graph=svg(box,'svg',{viewBox:'0 0 500 44',preserveAspectRatio:'none',class:'graph',role:'img','aria-label':'시간별 머리 높이 연기 농도'})
    box.append(el('small',{},'머리 높이 연기 농도(위로 갈수록 짙음)'))
    for (const part of splitPath(series,gap)) {
      svg(graph,'polyline',{points:part.map(([t,c])=>[500*t/end,42-40*c].join(',')).join(' '),
        stroke:'var(--accent)','stroke-width':2,fill:'none'})
    }
    marker=svg(graph,'line',{y1:0,y2:44,stroke:'var(--bad)'})
  }
  function show(t) {
    const p=position(path,t,gap)
    cursor.style.display=p?'':'none'
    if (p) {
      const [x,y]=sample(p)
      cursor.setAttribute('cx',x)
      cursor.setAttribute('cy',y)
    }
    for (const attr of ['x1','x2']) marker?.setAttribute(attr,500*t/end)
    output.replaceChildren(el('span',{},t.toFixed(1)+'초 · ',p?zoneName(fm,p[3]):'추적 기록 없음',
      ' · 머리 높이 연기 ',(p && nearest(series,t)?.[1]?.toFixed(2)) ?? '-'))
  }
  let frame
  function pause() {
    cancelAnimationFrame(frame)
    frame=null
    play.textContent='재생'
  }
  slider.oninput=()=>{pause();show(slider.valueAsNumber)}
  play.onclick=()=>{
    if (frame!=null) return pause()
    const initial=slider.valueAsNumber>=end?0:slider.valueAsNumber
    const begin=performance.now()
    play.textContent='일시 정지'
    function tick(now) {
      if (!box.isConnected) return pause()
      const t=Math.min(end,initial+(now-begin)*speed/1000)
      slider.value=t
      show(t)
      if (t>=end) pause()
      else frame=requestAnimationFrame(tick)
    }
    frame=requestAnimationFrame(tick)
  }
  show(0)
}
