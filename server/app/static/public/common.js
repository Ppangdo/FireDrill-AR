// Shared by the staff and report pages: token, requests, time, settings, top bar.
export const root=document.documentElement
const query=new URLSearchParams(location.search)
if(query.has('token')) {
  sessionStorage.setItem('token',query.get('token'))
  query.delete('token')
  const rest=query.toString()
  // The address bar may be on a projector: take the token out of it.
  history.replaceState(history.state,'',location.pathname+(rest?'?'+rest:'')+location.hash)
}
export const token=()=>sessionStorage.getItem('token')||''

export class ApiError extends Error {
  constructor(message,{status=0,code='',body=null}={}) {super(message);Object.assign(this,{status,code,body})}
  get offline() {return this.status===0}
  get missing() {return this.status===404&&this.code!=='not_found'}
}
let timeoutS=null
// Every request carries the token in the header. No request is sent again by itself.
export async function api(path,{method='GET',body}={}) {
  const headers={'X-Device-Token':token()}
  if(body!==undefined) headers['Content-Type']='application/json'
  let res
  try {
    res=await fetch(path,{method,headers,body:body===undefined?undefined:JSON.stringify(body),cache:'no-store',
      signal:timeoutS?AbortSignal.timeout(timeoutS*1000):undefined})
  } catch {throw new ApiError('서버에 닿지 않습니다')}
  const data=await res.json().catch(()=>null)
  if(!res.ok) throw new ApiError(data?.error?.message||String(res.status),{status:res.status,code:data?.error?.code||'',body:data})
  if(data===null) throw new ApiError('응답을 읽지 못했습니다')
  if(data.schema_version!==undefined&&data.schema_version!==1) notice('schema','서버 형식이 다릅니다(버전 '+data.schema_version+')')
  return data
}

// ---- settings (GET /staff/ui-config). No fallback numbers in the pages.
export const cfg={web:{},buttons:{}}
const missing=new Set()
export function need(key) {
  const [group,name]=key.split('.'),value=cfg[group]?.[name]
  if(value===undefined||value===null) {
    missing.add(key)
    notice('config','설정 빠짐: '+[...missing].join(', '))
    return null
  }
  return value
}
export async function loadConfig() {
  const data=await api('/staff/ui-config')
  Object.assign(cfg,{web:data.web??{},buttons:data.buttons??{}})
  timeoutS=need('web.request_timeout_s')
}

// ---- page start: 401 stops everything, a missing ui-config stops drawing.
export function stopPage(text) {
  document.querySelector('main').replaceChildren(el('p',{class:'stop'},text))
}
export async function boot(start) {
  if(sessionStorage.getItem('large')==='1') root.classList.add('large')
  try {
    await loadConfig()
  } catch(e) {
    if(e.status===401) return stopPage('토큰이 맞지 않습니다. 주소의 token= 을 확인하세요.')
    if(e.status===404) return stopPage('서버가 화면 설정을 주지 않습니다.')
    stopPage('서버에 닿지 않습니다.')
    return document.querySelector('main').append(el('button',{onclick:()=>location.reload()},'다시 연결'))
  }
  const scale=need('web.large_scale')
  if(scale) root.style.setProperty('--large',scale)
  await start()
}
export function toggleLarge() {
  const on=root.classList.toggle('large')
  sessionStorage.setItem('large',on?'1':'0')
  return on
}
export const pageLink=path=>path+'?token='+encodeURIComponent(token())

// Lines under the top bar that are about the page itself, one per key. Needs <div id="notices">.
export function notice(key,text) {
  const box=document.querySelector('#notices')
  if(!box) return
  let line=[...box.children].find(n=>n.dataset.key===key)
  if(!text) return line?.remove()
  if(!line) {line=el('p',{'data-key':key});box.append(line)}
  line.textContent=text
}

// ---- DOM. Text always goes in as a text node, so nothing from the server is read as HTML.
export function el(tag,attrs={},...children) {
  const node=document.createElement(tag)
  for(const [key,value] of Object.entries(attrs)) {
    if(value===null||value===undefined||value===false) continue
    if(key.startsWith('on')) node[key]=value
    else if(key==='style') node.style.cssText=value
    else node.setAttribute(key,value===true?'':value)
  }
  for(const child of children.flat(Infinity)) if(child!==null&&child!==undefined&&child!==false)
    node.append(child instanceof Node?child:document.createTextNode(String(child)))
  return node
}

// ---- time. "n seconds ago" compares two server times, never the browser clock.
export const secondsBetween=(older,newer)=>(Date.parse(newer)-Date.parse(older))/1000
export function duration(s) {
  if(s===null||s===undefined||!Number.isFinite(s)) return '-'
  s=Math.max(0,Math.floor(s))
  if(s<60) return s+'초'
  if(s<3600) return Math.floor(s/60)+'분 '+(s%60)+'초'
  if(s<86400) return Math.floor(s/3600)+'시간 '+Math.floor(s%3600/60)+'분'
  return Math.floor(s/86400)+'일'
}
export const ago=(iso,serverTime)=>iso?duration(secondsBetween(iso,serverTime))+' 전':'-'
const two=n=>String(n).padStart(2,'0')
export function clock(iso) {
  const d=new Date(iso)
  return Number.isNaN(+d)?'-':two(d.getHours())+':'+two(d.getMinutes())+':'+two(d.getSeconds())
}
export function dateTime(iso) {
  const d=new Date(iso)
  return Number.isNaN(+d)?'-':d.getFullYear()+'-'+two(d.getMonth()+1)+'-'+two(d.getDate())+' '+two(d.getHours())+':'+two(d.getMinutes())
}

// ---- names of zones and targets, from a map bundle (I4)
import {KINDS} from './labels_ko.js'
export const zoneName=(fm,id)=>id?fm?.zones.find(z=>z.id===id)?.name||id:'바깥'
export function targetName(fm,id) {
  const o=fm?.objects.find(i=>i.id===id)
  if(o) return (KINDS[o.kind]||o.kind)+'('+zoneName(fm,o.zone)+')'
  const e=fm?.edges.find(i=>i.id===id)
  if(e) return '문 손잡이('+zoneName(fm,e.from)+' ↔ '+zoneName(fm,e.to)+')'
  return id||'-'
}
// What a button may be paired with and what a stand-in press may target (I11).
export const targets=fm=>[...fm.objects.filter(o=>o.kind!=='window').map(o=>o.id),
  ...fm.edges.filter(e=>e.type==='door'&&e.handle).map(e=>e.id)]
