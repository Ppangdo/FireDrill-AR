// Top view uses [x,z]. Only the SVG viewport reverses the vertical axis.
export const flat = p => [p[0], p.at(-1)]
export const lift = ([x,z], y=0) => [x,y,z]
export const sub = (a,b) => [a[0]-b[0], a[1]-b[1]]
export const add = (a,b,t=1) => [a[0]+t*b[0], a[1]+t*b[1]]
export const dot = (a,b) => a[0]*b[0]+a[1]*b[1]
export const normal = ([x,z]) => [-z,x]
export const len = v => Math.hypot(...v)
export const dist = (a,b) => len(sub(a,b))
export const mid = (a,b) => add(a,sub(b,a),1/2)
export const sides = poly => poly.map((a,i)=>[a,poly[(i+1)%poly.length]])
export const area = poly => sides(poly).reduce((s,[a,b])=>s+dot(normal(a),b),0)/2
export const positive = poly => area(poly)<0 ? poly.slice().reverse() : poly
export const rectangle = (x,z,w,h) => [[x,z],[x+w,z],[x+w,z+h],[x,z+h]]
export function unit(v) {
  const l=len(v)
  if (!l) throw Error('서로 다른 두 점을 선택하세요.')
  return v.map(x=>x/l)
}
export function inside(poly,[x,z]) {
  let hit=false
  for (const [[a,b],[c,d]] of sides(poly))
    if ((b>z)!==(d>z) && x<a+(c-a)*(z-b)/(d-b)) hit=!hit
  return hit
}
export function project(p,a,b) {
  const v=sub(b,a)
  return add(a,v,Math.max(0,Math.min(1,dot(sub(p,a),v)/(dot(v,v)||1))))
}
export function nearest(d,p) {
  const segments=d.zones.flatMap(z=>sides(z.polygon))
  for (const w of d.walls) segments.push([flat(w.a),flat(w.b)])
  return segments.map(([a,b])=>{
    const q=project(p,a,b)
    return {a,b,q,distance:dist(p,q)}
  }).sort((a,b)=>a.distance-b.distance)[0]
}
export function snap(d,p,tol) {
  const points=[...d.corners.map(c=>flat(c.pos)),...d.zones.flatMap(z=>z.polygon)]
  const corner=points.sort((a,b)=>dist(a,p)-dist(b,p))[0]
  if (corner && dist(corner,p)<=tol) return corner.slice()
  const wall=nearest(d,p)
  return wall?.distance<=tol ? wall.q : p
}
export function frame(a,b,digits) {
  const [dx,dz]=sub(flat(b),flat(a)), L=Math.hypot(dx,dz)
  if (!L) throw Error('A와 B가 같은 위치입니다.')
  const c=dz/L,s=dx/L, angle=Math.atan2(dx,dz)*180/Math.PI
  const round=v=>Number(v.toFixed(digits)) || 0
  function point(p,inv=false) {
    const [x,z]=inv ? flat(p) : sub(flat(p),flat(a))
    const q=inv ? [a[0]+c*x+s*z,a[2]-s*x+c*z] : [c*x-s*z,s*x+c*z]
    if(p.length===3) q.splice(1,0,p[1]+(inv?a[1]:-a[1]))
    return inv ? q : q.map(round)
  }
  return {L,point,round,angle,y:a[1]}
}

// Keep the same intersection coordinates on both new outlines.
export function cut(poly,a,b) {
  const n=normal(unit(sub(b,a))), side=p=>dot(n,sub(p,a))
  const halves=[[],[]], hits=[]
  for(const [p,q] of sides(poly)) {
    const u=side(p),v=side(q)
    if(u>=0) halves[0].push(p)
    if(u<=0) halves[1].push(p)
    if(!u) hits.push(p.slice())
    if(u*v<0) {
      const r=add(p,sub(q,p),u/(u-v))
      hits.push(r)
      halves.forEach(h=>h.push(r.slice()))
    }
  }
  if(hits.length!==2 || halves.some(h=>!(area(h)>0))) throw Error('윤곽을 두 번 가로지르는 선을 그으세요.')
  return {halves,hits}
}

// Subdivide partial shared walls at all endpoints, cancel opposite segments,
// then walk the single remaining boundary. Reject disconnected rings and holes.
export function union(a,b) {
  const points=[...a,...b], edges=[]
  const same=(p,q)=>dist(p,q)<=Number.EPSILON*Math.max(1,len(p),len(q))*16
  for(const [p,q] of [...sides(a),...sides(b)]) {
    const chain=points.filter(r=>same(r,project(r,p,q))).sort((x,y)=>dist(x,p)-dist(y,p))
    for(let i=1;i<chain.length;i++) {
      const x=chain[i-1],y=chain[i]
      if(same(x,y)) continue
      const j=edges.findIndex(([u,v])=>same(x,v)&&same(y,u))
      if(j<0) edges.push([x,y])
      else edges.splice(j,1)
    }
  }
  const result=[]
  let next=edges[0]?.[0]
  while(edges.length) {
    const choices=edges.filter(([x])=>same(x,next))
    if(choices.length!==1 || result.some(x=>same(x,next))) throw Error('벽을 공유하는 두 구역을 고르세요.')
    result.push(next)
    next=edges.splice(edges.indexOf(choices[0]),1)[0][1]
  }
  if(!result.length || !same(next,result[0])) throw Error('윤곽을 합칠 수 없습니다.')
  return result
}

export function proposals(zone,edges,cfg) {
  const [a,b]=sides(zone.polygon).sort(([p,q],[r,s])=>dist(r,s)-dist(p,q))[0]
  const count=Math.ceil(dist(a,b)/cfg.corridor_split_len_m)
  const dir=unit(sub(b,a)), along=p=>dot(sub(flat(p),a),dir)
  const spans=edges.filter(e=>[e.from,e.to].includes(zone.id)&&e.type==='door')
    .map(e=>[along(e.jamb_left),along(e.jamb_right)].sort((x,y)=>x-y)).sort((x,y)=>x[0]-y[0])
  return Array.from({length:count-1},(_,i)=>{
    let offset=dist(a,b)*(i+1)/count
    for(const [lo,hi] of spans) if(offset>=lo && offset<=hi) offset=hi+cfg.snap_m
    const p=add(a,dir,offset)
    return [p,add(p,normal(dir))]
  })
}
