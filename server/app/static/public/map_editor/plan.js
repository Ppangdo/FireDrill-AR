import * as g from './geom.js'
import * as m from './model.js'

export function target(issue,fm) {
  if(issue.target) return issue.target
  const match=issue.path?.match(/(edges|zones|objects|npcs)\[(\d+)\]/)
  return match ? fm[match[1]][match[2]]?.id : null
}

export class Plan {
  constructor(svg,action) {
    this.svg=svg
    this.scale=44
    this.origin=[svg.clientWidth/2,svg.clientHeight/2]
    this.action=action
    svg.onwheel=e=>{
      e.preventDefault()
      const p=[e.offsetX,e.offsetY],before=this.scale
      this.scale=Math.min(500,Math.max(6,before*Math.exp(-e.deltaY/600)))
      this.origin=g.add(p,g.sub(this.origin,p),this.scale/before)
      this.draw()
    }
    svg.onpointerdown=e=>{
      const el=e.target
      this.drag={start:[e.offsetX,e.offsetY],origin:this.origin,id:el.dataset.id,part:el.dataset.part}
      svg.setPointerCapture(e.pointerId)
    }
    svg.onpointermove=e=>{
      if(!this.drag) return
      const {start,origin,id,part}=this.drag
      const end=[e.offsetX,e.offsetY]
      if(g.dist(start,end)<4) return
      if(!this.state.mode&&!part&&!id) {
        this.origin=g.add(origin,g.sub(end,start))
        this.drag.pan=true
      } else this.preview=[start,end]
      this.draw()
    }
    svg.onpointercancel=()=>{this.drag=this.preview=null;this.draw()}
    svg.onpointerup=e=>{
      if(!this.drag) return
      const {start,id,part,pan}=this.drag
      const end=[e.offsetX,e.offsetY]
      this.drag=this.preview=null
      if(!pan) action(this.world(start),this.world(end),id,part,g.dist(start,end)>4)
      this.draw()
    }
    new ResizeObserver(()=>this.draw()).observe(svg)
  }
  world([x,y]) {return [(x-this.origin[0])/this.scale,(this.origin[1]-y)/this.scale]}
  pixel([x,z]) {return [this.origin[0]+x*this.scale,this.origin[1]-z*this.scale]}
  focus(p) {
    this.origin=[this.svg.clientWidth/2-p[0]*this.scale,this.svg.clientHeight/2+p[1]*this.scale]
    this.draw()
  }
  fit() {
    const points=this.state.fm.zones.flatMap(z=>z.polygon)
    if(!points.length) {this.scale=44;this.focus([0,0]);return}
    const bounds=[0,1].map(i=>points.map(p=>p[i]))
    const a=bounds.map(v=>Math.min(...v)),b=bounds.map(v=>Math.max(...v))
    this.scale=Math.max(6,Math.min(150,(this.svg.clientWidth-120)/(b[0]-a[0]),(this.svg.clientHeight-170)/(b[1]-a[1])))
    this.focus(g.add(g.mid(a,b),[0,20/this.scale])) // room for the tool bar at the top
  }
  jump(id) {
    const p=this.positions.get(id)
    if(!p) return
    this.focus(p)
    for(const el of this.svg.querySelectorAll('[data-id]')) if(el.dataset.id===id) el.classList.add('flash')
  }
  draw(state=this.state) {
    if(!state) return
    this.state=state
    const {fm,draft,ids,tab,selected,issues,points,lines,scenario}=state
    const svg=this.svg,s=this.scale,[ox,oy]=this.origin,W=svg.clientWidth,H=svg.clientHeight
    svg.replaceChildren()
    const positions=this.positions=new Map()
    const element=(name,attrs,id,part)=>{
      const el=document.createElementNS('http://www.w3.org/2000/svg',name)
      for(const [key,value] of Object.entries(attrs)) el.setAttribute(key,value)
      if(id) el.dataset.id=id
      if(part) el.dataset.part=part
      svg.append(el)
      return el
    }
    const text=(p,label,dy=0)=>{
      const [x,y]=this.pixel(p)
      element('text',{x,y:y+dy}).textContent=label
    }
    const line=([x1,y1],[x2,y2],stroke,width,id,part,dash='')=>
      element('line',{x1,y1,x2,y2,stroke,'stroke-width':width,'stroke-dasharray':dash},id,part)
    const dot=(p,r,fill,id,part)=>{
      const [cx,cy]=this.pixel(p)
      element('circle',{cx,cy,r,fill,stroke:'var(--card)','stroke-width':1},id,part)
    }
    for(let x=ox%s;x<W;x+=s) line([x,0],[x,H],'var(--grid)',1)
    for(let y=oy%s;y<H;y+=s) line([0,y],[W,y],'var(--grid)',1)
    line([ox,0],[ox,H],'var(--line)',2)
    line([0,oy],[W,oy],'var(--line)',2)
    const scale=document.querySelector('#scale'),bar=document.createElement('span')
    bar.style.width=s+'px'
    scale.replaceChildren(bar,'1 m　+X →　+Z ↑')
    const colors={room:'#739cca',corridor:'#9ba7b5',stair:'#bf9d69',exit:'#16a34a',refuge:'#32b8ba',elevator_lobby:'#af91d1'}
    for(const z of fm.zones) {
      const poly=z.polygon
      const c=poly.reduce((p,q)=>g.add(p,q,1/poly.length),[0,0])
      positions.set(z.id,c)
      element('polygon',{points:poly.map(p=>this.pixel(p).join(',')).join(' '),fill:colors[z.type]||'#999',
        'fill-opacity':selected===z.id ? .36 : .18,stroke:selected===z.id?'var(--accent)':'var(--muted)','stroke-width':selected===z.id?3:2},z.id)
      text(c,z.name||m.zones[z.type],4)
    }
    for(const w of draft.walls) {
      const a=g.flat(w.a),b=g.flat(w.b)
      positions.set(w.id,g.mid(a,b))
      line(this.pixel(a),this.pixel(b),'var(--muted)',2,w.id)
    }
    for(const h of draft.hints) text(g.flat(h.pos),h.label,-14)
    for(const e of fm.edges) {
      const a=this.pixel(g.flat(e.jamb_left)),b=this.pixel(g.flat(e.jamb_right))
      positions.set(e.id,m.center(e))
      line(a,b,e.id===selected?'var(--accent)':'var(--text)',10,e.id)
      line(a,b,e.type==='door'?'#d3a267':'var(--card)',6,e.id)
      if(e.handle) dot(g.flat(e.handle),5,'#bd6c19',e.id,'handle')
    }
    if(tab===1) {
      const z=fm.zones.find(z=>z.id===selected)
      z?.polygon.forEach((p,i)=>dot(p,5,'var(--accent)',z.id,'vertex'+i))
    }
    for(const c of draft.corners) {
      const p=g.flat(c.pos),key=Object.keys(ids).find(k=>ids[k]===c.id)
      positions.set(c.id,p)
      if(tab===0||key&&!state.mode) {
        dot(p,key?8:6,key?'#14804a':'var(--accent)',c.id,'corner')
        if(tab!==0) svg.lastChild.setAttribute('pointer-events','none')
        if(key) text(p,key,-11)
      }
    }
    const marks=[...fm.objects,...fm.npcs]
    if(fm.fire?.pos) marks.push({id:'fire',pos:fm.fire.pos})
    if(scenario.player_spawn?.pos) marks.push({id:'spawn',...scenario.player_spawn})
    for(const item of marks) {
      const p=g.flat(item.pos),id=item.id
      positions.set(id,p)
      if(id==='spawn') {
        const r=item.yaw*Math.PI/180
        line(this.pixel(p),g.add(this.pixel(p),[Math.sin(r),-Math.cos(r)],27),'var(--accent)',4,id)
      }
      dot(p,id===selected?10:7,id==='fire'?'var(--bad)':id==='spawn'?'var(--accent)':'#14804a',id,'move')
      text(p,({fire:'불',spawn:'출발점'})[id]||m.kinds[item.kind]||scenario.npcs.find(n=>n.id===id)?.name||'사람',-12)
    }
    for(const issue of issues) {
      const id=target(issue,fm),p=positions.get(id)
      if(p) {
        const [cx,cy]=this.pixel(p)
        element('circle',{cx,cy,r:14,fill:'none',stroke:issue.level==='error'?'var(--bad)':'var(--warn)','stroke-width':3,'pointer-events':'none'})
      }
    }
    for(const [a,b] of lines) {
      const v=g.unit(g.sub(b,a))
      line(g.add(this.pixel(a),[v[0],-v[1]],-W-H),g.add(this.pixel(a),[v[0],-v[1]],W+H),'var(--accent)',2,null,null,'6 4')
    }
    points.forEach((p,i)=>{
      if(i) line(this.pixel(points[i-1]),this.pixel(p),'var(--accent)',2)
      dot(p,5,'var(--accent)')
    })
    if(this.preview) line(...this.preview,'var(--accent)',2)
  }
}
