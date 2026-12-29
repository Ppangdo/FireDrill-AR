import {api, boot, clock, dateTime, duration, el, need, notice, pageLink, root, stopPage,
  targetName, toggleLarge, zoneName} from './common.js'
import {ABORT_BY, ABORT_REASONS, ACK_REASONS, CHECKS, CHECKS_SHORT, CLOSED_BY, EVENTS,
  EVIDENCE, GRADES, KINDS, OUTCOMES, PRESS_REASONS, PRESS_STATES, SOURCES, TOWELS, ko} from './labels_ko.js'
import {classes, classKey, className, dateRange, matches, query, students} from './reports_logic.js'
import {drawMap} from './mapview.js'

const main = document.querySelector('main')
const form = document.querySelector('#filters')
const maps = new Map()
const names = new Map()
const encode = encodeURIComponent
const link = (href,text)=>el('a',{href},text)
const button = (text,onclick)=>el('button',{type:'button',onclick},text)
const line = (...children)=>el('div',{class:'line'},children)
const small = text=>el('small',{},text)
const title = text=>el('h2',{},text)
const warning = text=>el('p',{class:'warn'},text)
const td = (...content)=>el('td',{},content)
const row = (...cells)=>el('tr',{},cells.map(c=>c instanceof HTMLTableCellElement?c:td(c)))
const classUrl = key=>'#/class/'+key
const runUrl = r=>'#/run/'+encode(r.run_id)
const mapName = r=>(maps.get(r.floor_map_id) || r.floor_map_id || 'PC 데모')+
  (r.floor_map_version?' v'+r.floor_map_version:'')
const result = r=>!r.ended_at?'진행 중':r.outcome?ko(OUTCOMES,r.outcome):'평가 없음'
const errorText = e=>e.missing?'서버가 아직 지원하지 않습니다':e.message
let filters, generation=0, stopped=false, retry, lastRead

function table(headers, rows, cls='') {
  return el('div',{class:'scroll'},el('table',{class:cls},
    el('thead',{},el('tr',{},headers.map(h=>el('th',{scope:'col'},h)))),el('tbody',{},rows)))
}

function clickable(tr, href) {
  if (href) {
    tr.classList.add('clickable')
    tr.onclick = e=>{
      if (!e.target.closest('a,button') && !getSelection().toString()) location.hash=href
    }
  }
  return tr
}

function tabs(key, summary=false) {
  const base = classUrl(key)
  const tab = (href,label,on)=>el('a',{href,class:'button','aria-current':on?'page':null},label)
  return line(link('#/','반 목록'),title(className(key)),tab(base,'학생',!summary),
    key!=='other' && tab(base+'/summary','반 요약',summary))
}

function classList(rows) {
  const list = classes(rows)
  return [line(title('반 목록'),small('훈련 '+rows.length+'회')),
    list.length ? table(['반','학생 수','훈련 수','마지막 훈련'],list.map(c=>{
      const href=classUrl(c.key)
      return clickable(row(link(href,className(c.key)),c.count+'명',c.runs+'회',dateTime(c.last)),href)
    })) : '조건에 맞는 훈련이 없습니다.']
}

function studentView(key, rows, params) {
  const filter = params.has('grade') || params.has('outcome') ? Object.fromEntries(params) : null
  const hidden = sessionStorage.getItem('hideScores')==='1'
  const toggle = el('input',{type:'checkbox',checked:hidden})
  const box = el('section',{class:hidden?'masked':''})
  toggle.onchange = ()=>{
    box.classList.toggle('masked',toggle.checked)
    sessionStorage.setItem('hideScores',toggle.checked?'1':'0')
  }
  const label = filter && (filter.outcome?ko(OUTCOMES,filter.outcome):
    (names.get(filter.id)||filter.id)+' · '+ko(GRADES,filter.grade))
  box.append(line(el('label',{},toggle,' 점수 가리기'),filter && el('span',{class:'score'},label),
    filter && link(classUrl(key),'필터 해제')))
  const body=[]
  for (const {code,runs} of students(rows,key)) {
    const graded = filter ? runs.filter(r=>r.outcome) : runs
    const candidates = filter?.basis==='latest' ? graded.slice(0,1) : graded
    const shown = candidates.filter(r=>matches(r,filter))
    if (!shown.length) continue
    const history = button('이전 기록',()=>{
      const open = history.getAttribute('aria-expanded')!=='true'
      history.setAttribute('aria-expanded',String(open))
      history.textContent=open?'접기':'이전 기록'
      for (const tr of older) tr.hidden=!open
    })
    history.dataset.student=code
    history.setAttribute('aria-expanded','false')
    const older=[]
    shown.forEach((r,i)=>{
      const href=r.ended_at?runUrl(r):null
      const number=i?'시도 '+r.attempt:key==='other'?code||'학번 없음':code.split('-').at(-1)
      const flags=[CHECKS_SHORT[r.server_check_status],r.closed_by && '서버가 닫음',
        r.staff_input_count && '대신 누르기 '+r.staff_input_count+'회'].filter(Boolean)
      const tr=clickable(row(href?link(href,number):number,i?'':runs.length+'회',
        [dateTime(r.started_at),' · ',mapName(r)],
        el('td',{class:'score'},result(r)),el('td',{class:'score'},r.outcome==='aborted'?'중단':r.total_pct==null?'-':r.total_pct+'점'),
        flags.join(' · '),!i && shown.length>1 && history),href)
      if (i) {
        tr.classList.add('previous')
        tr.hidden=true
        older.push(tr)
      }
      body.push(tr)
    })
  }
  const grid=table(['번호','훈련 횟수',filter?'해당 훈련':'최근 훈련','결과','총점','표시','기록'],body)
  for (const th of grid.querySelectorAll('th:nth-child(4),th:nth-child(5)')) th.classList.add('score')
  box.append(body.length?grid:'조건에 맞는 학생이 없습니다.')
  return [tabs(key),box]
}

function reportAlerts(data, fm, itemName) {
  const {server_check:check,staff_inputs:inputs,button_log:log}=data
  const fold=(label,content)=>el('details',{},el('summary',{},label),content)
  const target=id=>targetName(fm,id)
  const alerts=[]
  if (check && check.status!=='match') {
    const label=ko(CHECKS,check.status)+' · 점수는 폰 결과가 정본입니다'
    alerts.push(check.diff.length?fold(label,table(['항목','폰','서버'],check.diff.map(d=>
      row(itemName(d.item),value(d.phone),value(d.server))))):warning(label))
  }
  if (inputs.length) alerts.push(fold('선생님 대신 누르기 '+inputs.length+'회',
    table(['경과','대상','이벤트'],inputs.map(i=>row(i.t+'초',target(i.target_id),ko(EVENTS,i.type))))))
  if (log.length) alerts.push(fold('버튼 기록 '+log.length+'건',
    table(['시각','대상','출처','전달','응답','지연'],[...log].sort((a,b)=>Date.parse(a.received_at)-Date.parse(b.received_at)).map(p=>row(clock(p.received_at),target(p.target_id),
      ko(SOURCES,p.source),p.routed?'넘김':'넘기지 않음 · '+ko(PRESS_REASONS,p.reason),
      [ko(PRESS_STATES,p.ack?.result??p.state),p.ack?.reason && ' · '+ko(ACK_REASONS,p.ack.reason)],
      p.latency_ms==null?'-':Math.round(p.latency_ms)+' ms')))))
  return alerts
}

function value(v) {
  if (v==null) return '-'
  if (Array.isArray(v)) return v.map(value).join(', ')||'-'
  return typeof v==='object'?JSON.stringify(v):String(v)
}

function evaluationView({evaluation:ev,report_text:text,items_meta}) {
  if (!ev) return warning('평가 결과가 없습니다(중단, 서버가 닫음, 또는 전송 실패)')
  const meta=new Map(items_meta.map(i=>[i.id,i]))
  const words=new Map(text?.items.map(i=>[i.id,i]))
  const items=[...ev.items].sort((a,b)=>(a.grade==='na')-(b.grade==='na'))
  const rows=items.map(i=>{
    const m=meta.get(i.id), w=words.get(i.id)
    const evidence=Object.entries(i.evidence).map(([k,v])=>el('div',{},ko(EVIDENCE,k),' ',k==='towel'?ko(TOWELS,v):value(v)))
    const tr=row([m?.name||i.id,small(m?.rule_ref||i.rule_ref)],
      [el('strong',{class:i.grade},ko(GRADES,i.grade)),small(i.grade==='na'?'-':i.points+' / '+i.max)],
      evidence.length?evidence:'-',w?[w.good && '잘한 점 · '+w.good,w.improve && '고칠 점 · '+w.improve,
        w.guideline && small('행동요령 · '+w.guideline)]:'')
    if (i.grade==='na') tr.className='muted'
    return tr
  })
  return el('section',{},title('항목별 평가'),text?el('p',{},text.summary,
    small(text.fallback_used?'LLM 대신 기본 문장 · 점수는 규칙으로 계산했습니다':'문장은 AI가 썼고 점수는 규칙으로 계산했습니다')):small('문장 없음'),
    table(['항목 · 조항','등급 · 점수','근거','잘한 점 · 고칠 점 · 행동요령'],rows,'items'))
}

function navigation(run, rows) {
  const key=classKey(run.participant_code)
  const list=students(rows,key)
  const at=list.findIndex(s=>s.code===run.participant_code)
  function adjacent(step,label) {
    if (at<0) return null
    for (let i=at+step;list[i];i+=step) {
      const next=list[i].runs.find(r=>r.ended_at)
      if (next) return link(runUrl(next),label)
    }
  }
  return el('nav',{class:'line noprint'},link(classUrl(key),'반으로'),adjacent(-1,'이전 학생'),adjacent(1,'다음 학생'),
    key!=='other' && link(classUrl(key)+'/summary','반 요약'),
    el('a',{href:pageLink('/runs/'+encode(run.run_id)+'/export'),download:true},'CSV 내려받기'),button('인쇄',()=>window.print()))
}

async function detail(id) {
  const data=await api('/reports/'+encode(id))
  const {run:r,evaluation:ev}=data
  const key=classKey(r.participant_code)
  if (!r.ended_at) return [tabs(key),title('진행 중')]
  let mapError, listError
  const recover=(e,show)=>{if (e.status===401) throw e; show(errorText(e))}
  const [bundle,listing]=await Promise.all([
    r.floor_map_id && api('/maps/'+encode(r.floor_map_id)+'/versions/'+r.floor_map_version)
      .catch(e=>recover(e,msg=>mapError=msg)),
    api('/reports?'+query(filters,key)).catch(e=>recover(e,msg=>listError=msg))
  ])
  const fm=bundle?.floor_map
  const itemName=id=>id==='total_pct'?'총점':id==='outcome'?'결과':data.items_meta.find(m=>m.id===id)?.name||id
  const abort=r.abort?' — '+ko(ABORT_BY,r.abort.by)+(r.abort.reason?'('+ko(ABORT_REASONS,r.abort.reason)+')':''):''
  const outcome=r.outcome==='aborted'||r.abort
  const score=outcome?'중단':ev?ev.total_pct+'점':result(r)
  const head=el('div',{class:'report-head'},el('div',{},title(r.participant_code+' · '+dateTime(r.started_at)),
    (bundle?.name?bundle.name+' v'+r.floor_map_version:mapName(r))+' · '+(bundle?.scenarios.find(s=>s.id===r.scenario_id)?.title||r.scenario_id)+
    ' · '+r.attempt+'회차'+(ev?' · '+duration(ev.elapsed_s):''),r.closed_by && warning(ko(CLOSED_BY,r.closed_by))),
    el('div',{},el('strong',{},!outcome && ev && result(r)+' · ',score,abort),
      outcome && ev && small('중단 전까지 '+ev.total_pct+'점 (비교에 쓰지 않음)')))
  const plan=el('section',{class:'plan'},title('이동 경로'))
  if (mapError) plan.append(warning('맵 v'+r.floor_map_version+'를 불러오지 못함 · '+mapError))
  drawMap(plan,fm,data,{el,zoneName,kind:k=>ko(KINDS,k),margin:need('web.map_margin_m'),
    gap:need('web.path_gap_s'),speed:need('web.replay_speed')})
  return [head,...reportAlerts(data,fm,itemName),el('div',{class:'split'},plan,evaluationView(data)),
    listError && warning(listError),navigation(r,listing?.reports||[])]
}

function summaryView(key,data) {
  const {basis,student_count,run_count,total_pct,items_meta,items,outcomes,most_missed}=data
  for (const i of items_meta) names.set(i.id,i.name)
  const base=classUrl(key)
  const url=filter=>base+'?'+new URLSearchParams({...filter,basis})
  const choice=(id,text)=>el('a',{class:'button',href:base+'/summary?basis='+id,
    'aria-current':basis===id?'page':null},text)
  const bar=(n,max)=>el('progress',{max:max||1,value:n??0})
  const number=n=>n==null?'-':n.toLocaleString('ko-KR',{maximumFractionDigits:0})+'점'
  const unit=basis==='latest'?'명':'회'
  const outcomesView=Object.entries(outcomes).map(([outcome,n])=>
    el('a',{class:'bar',href:url({outcome})},ko(OUTCOMES,outcome),bar(n,run_count),el('span',{},n+unit)))
  const top=need('web.missed_top_n')
  const missed=most_missed.slice(0,top??0).map(id=>{
    const m=items_meta.find(i=>i.id===id)
    return el('li',{},link(url({id,grade:'poor'}),m?.name||id),' · 미흡 '+items.find(i=>i.id===id)?.poor_n+unit,small(m?.guideline))
  })
  const ratios=[...items].sort((a,b)=>(a.avg_ratio??Infinity)-(b.avg_ratio??Infinity)).map(i=>{
    const pct=i.avg_ratio==null?'-':i.avg_ratio.toLocaleString('ko-KR',{style:'percent'})
    const grade=g=>link(url({id:i.id,grade:g}),ko(GRADES,g)+' '+i[g+'_n'])
    return row(names.get(i.id)||i.id,el('a',{class:'ratio',href:url({id:i.id,grade:'poor'})},
      bar(i.avg_ratio,1),el('span',{},pct)),(i.graded_n+i.na_n)+unit+' 중 '+i.graded_n+unit+' 해당',line(grade('good'),grade('normal'),grade('poor'),grade('na')))
  })
  return [tabs(key,true),line(title('학생 '+student_count+'명 · 훈련 '+run_count+'회'),choice('latest','학생별 최근 1회'),choice('all','모든 훈련')),
    !filters.floor_map_id && data.floor_map_ids.length>1 && warning('맵이 섞여 있습니다. 시나리오에 따라 평가 항목이 다를 수 있습니다.'),
    el('div',{class:'split summary'},el('section',{},title(basis==='latest'?'결과별 인원':'결과별 훈련'),outcomesView,title('총점'),
      '평균 '+number(total_pct.avg)+' · 최저 '+number(total_pct.min)+' · 최고 '+number(total_pct.max),
      small('중단한 훈련은 총점과 항목별 평균에서 제외합니다.'),
      top!=null && title('많이 놓친 항목'),top!=null && (missed.length?el('ol',{},missed):'미흡 항목 없음')),
      el('section',{},title('항목별 평균'),small('막대를 누르면 미흡 기록을, 등급을 누르면 해당 등급의 기록을 봅니다.'),
        table(['항목','평균 득점률','평가 대상','등급별 기록'],ratios,'ratios')))]
}

async function content() {
  const [path,search]=location.hash.slice(1).split('?')
  const params=new URLSearchParams(search)
  const [,section,id,tab]=(path||'/').split('/')
  if (section==='run' && id) return detail(decodeURIComponent(id))
  const key=section==='class' && /^(other|[1-9]\d?-[1-9]\d?)$/.test(id)?id:null
  if (key && key!=='other' && tab==='summary') {
    const basis=params.get('basis')==='all'?'all':'latest'
    return summaryView(key,await api('/reports/summary?'+query(filters,key,basis)))
  }
  const data=await api('/reports?'+query(filters,key))
  return key?studentView(key,data.reports,params):classList(data.reports)
}

async function render() {
  if (stopped) return
  const current=++generation
  clearTimeout(retry)
  main.setAttribute('aria-busy','true')
  try {
    const children=await content()
    if (current!==generation) return
    const view=el('div',{},children)
    if (main.dataset.route===location.hash) {
      const open=new Set([...main.querySelectorAll('[data-student][aria-expanded=true]')].map(b=>b.dataset.student))
      for (const b of view.querySelectorAll('[data-student]')) if (open.has(b.dataset.student)) b.click()
      const offsets=[...main.querySelectorAll('.scroll')].map(box=>box.scrollLeft)
      main.replaceChildren(view)
      view.querySelectorAll('.scroll').forEach((box,i)=>box.scrollLeft=offsets[i]||0)
    } else {
      main.replaceChildren(view)
      main.dataset.route=location.hash
    }
    lastRead=performance.now()
    main.classList.remove('stale')
    notice('connection','')
  } catch(e) {
    if (current!==generation) return
    if (e.status===401) {
      stopped=true
      return stopPage('토큰이 맞지 않습니다. 주소의 token= 을 확인하세요.')
    }
    if (e.offline) {
      notice('connection','서버 연결 끊김'+(lastRead?' — 마지막 갱신 '+duration((performance.now()-lastRead)/1000)+' 전':''))
      main.classList.add('stale')
      const interval=need('web.staff_poll_s')
      if (interval) retry=setTimeout(render,interval*1000)
    }
    if (!e.offline || !lastRead) main.replaceChildren(line(link('#/','반 목록'),warning(errorText(e)),button('다시 시도',render)))
  } finally {
    if (current===generation) main.removeAttribute('aria-busy')
  }
}

boot(async ()=>{
  document.querySelector('#staff').href=pageLink('/staff')
  const large=document.querySelector('#large')
  large.disabled=need('web.large_scale')==null
  large.setAttribute('aria-pressed',String(root.classList.contains('large')))
  large.onclick=()=>large.setAttribute('aria-pressed',String(toggleLarge()))
  const select=form.elements.floor_map_id
  let today=new Date()
  try {
    const data=await api('/maps')
    today=new Date(data.server_time)
    for (const m of data.maps) {
      maps.set(m.floor_map_id,m.name)
      select.append(el('option',{value:m.floor_map_id},m.name))
    }
  } catch(e) {
    if (e.status===401) return stopPage('토큰이 맞지 않습니다. 주소의 token= 을 확인하세요.')
    select.disabled=true
    notice('maps','맵 목록 · '+errorText(e))
  }
  const saved=sessionStorage.getItem('reportFilters')
  filters=saved?JSON.parse(saved):dateRange(today,need('web.reports_default_days'))
  for (const field of ['from','to','floor_map_id']) form.elements[field].value=filters[field]||''
  if (!select.value) delete filters.floor_map_id
  form.hidden=false
  form.onsubmit=e=>{
    e.preventDefault()
    const next=Object.fromEntries(new FormData(form))
    if (next.from && next.to && next.from>next.to) return notice('date','종료일은 시작일 이후로 선택하세요.')
    notice('date','')
    filters=next
    sessionStorage.setItem('reportFilters',JSON.stringify(filters))
    if (location.hash.startsWith('#/run/')) location.hash='#/'
    else render()
  }
  if (!location.hash) history.replaceState(history.state,'',location.pathname+location.search+'#/')
  window.addEventListener('hashchange',render)
  await render()
})
