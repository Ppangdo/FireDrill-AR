import {api, boot, need, el, notice, pageLink, stopPage, toggleLarge, root,
  ago, duration, clock, zoneName, targetName, targets} from './common.js'
import {ko, PHASES, STATES, SOURCES, PRESS_REASONS} from './labels_ko.js'
import {signals, result, stale, warnings, installation, sortedButtons} from './staff_logic.js'

const $ = id => document.getElementById(id)
const div = (cls = '', ...children) => el('div', {class:cls}, children)
const btn = (label, onclick) => el('button', {type:'button', onclick}, label)
const enc = encodeURIComponent
const line = (...children) => div('line', children)
const web = {}
const data = {runs:[], devices:[], buttons:[], maps:[]}
const failures = new Map(), loading = new Set(), bundles = new Map()
const timers = [], boots = new Map()
let stopped = false, lastGood, serverTime, buttonTime, recent = false
let install = JSON.parse(sessionStorage.getItem('staff.install') || 'null')
const mapName = fm => [...data.maps,...data.runs].find(m => m.floor_map_id === fm)?.name ?? fm
const pairs = fm => data.buttons.flatMap(b => b.pairs.filter(p => p.floor_map_id === fm))
const versionKey = (fm,v) => fm + '/' + v
const floor = (fm,v) => bundles.get(versionKey(fm,v))?.floor_map
// A phone whose run has ended has no map of its own: name the zone only when one map has it.
const floorWith = zone => {
  const maps = new Map([...bundles.values()].map(b => b.floor_map)
    .filter(m => m.zones.some(z => z.id === zone)).map(m => [m.floor_map_id,m]))
  return maps.size === 1 ? [...maps.values()][0] : undefined
}
const latest = fm => floor(fm, data.maps.find(m => m.floor_map_id === fm)?.latest_version)
const unavailable = '서버가 아직 지원하지 않습니다'
const disconnected = () => ['runs','devices','buttons','command'].some(key =>
  failures.has(key) && failures.get(key).status !== 404)
const message = (node, value, cls = '') => {
  if (node.textContent !== String(value)) node.replaceChildren(el('span', {}, value))
  if (node.className !== cls) node.className = cls
}

// Keep each control and its handlers alive across snapshots, including open details and forms.
function sync(parent, items, key, create) {
  const old = new Map([...parent.children].filter(n => n.itemKey != null).map(n => [n.itemKey,n]))
  let cursor = parent.firstElementChild
  while (cursor && cursor.itemKey == null) cursor = cursor.nextElementSibling
  for (const item of items) {
    const id = key(item)
    const node = old.get(id) ?? create(item)
    node.itemKey = id
    old.delete(id)
    node.update?.(item)
    if (node !== cursor) {
      if (node.parentNode && parent.moveBefore) parent.moveBefore(node, cursor)
      else parent.insertBefore(node, cursor)
    }
    cursor = node.nextElementSibling
  }
  for (const node of old.values()) node.remove()
}

function options(select, choices) {
  const value = select.value
  sync(select, choices, c => c[0], ([id]) => {
    const o = el('option', {value:id})
    o.update = ([,label]) => {
      if (o.textContent !== label) o.replaceChildren(el('span',{},label).firstChild)
    }
    return o
  })
  if (select.value !== value && choices.some(c => c[0] === value)) select.value = value
}

function unauthorized(e) {
  if (e.status !== 401) return false
  stopped = true
  timers.forEach(clearInterval)
  document.querySelector('header').hidden = true
  $('notices').replaceChildren()
  stopPage('토큰이 맞지 않습니다. 주소의 token= 을 확인하세요.')
  return true
}

function connection() {
  const offline = disconnected()
  $('dashboard').classList.toggle('offline', offline)
  const since = lastGood == null ? '' : ' — 마지막 갱신 ' + duration((performance.now()-lastGood)/1000) + ' 전'
  message($('connection'), offline ? '서버 연결 끊김' + since :
    serverTime ? '서버 연결됨 · ' + clock(serverTime) + ' 갱신' : '서버 연결 중', offline ? 'bad' : '')
}

async function command(control, output, path, method = 'POST', body) {
  if (stopped || control.disabled || control.busy) return
  control.busy = control.disabled = true
  message(output, '보내는 중…', 'muted')
  try {
    const response = await api(path, {method,body})
    message(output, '보냄', 'ok')
    return response
  } catch (e) {
    if (unauthorized(e)) return
    if (e.offline || e.status >= 500) failures.set('command',e)
    let text = e.message
    if (path.startsWith('/staff/abort/') && e.status === 404) text = '실패: 기기가 연결돼 있지 않습니다'
    if (path === '/staff/press') text = e.code === 'unknown_target' ?
      '이 맵 버전에 없는 대상입니다' : '보내지 못함: ' + text
    message(output, text, 'bad')
    if (e.code === 'unknown_target') {
      const row = data.runs.find(m => m.floor_map_id === body.floor_map_id)
      if (row?.active_run) fetchBundle(row.floor_map_id,row.active_run.floor_map_version,true)
      pollMaps()
    }
  } finally {
    control.busy = control.disabled = false
    render()
    pollStaff()
  }
}

function phonePanel(id, run) {
  const info = line(), output = div(), stats = line()
  const abort = $('abort').content.firstElementChild.cloneNode(true)
  abort.onclick = () => {
    if (confirm(id + ' 훈련을 비상 중단하시겠습니까?'))
      command(abort, output, '/staff/abort/' + enc(id))
  }
  const close = btn('맵 잠금 풀기', () => {
    if (confirm('이 run을 닫습니다. 레포트에는 닫힘(교관)으로 남습니다'))
      command(close, output, '/staff/runs/' + enc(run.run_id) + '/close')
  })
  close.className = 'noprint'
  const panel = div('phone', line(info,div('space'),abort,run && close),stats,output)
  panel.close = close
  panel.update = (d, fm, current) => {
    const s = d?.status, connected = d?.connected ?? current?.device_connected
    const old = stale(d, web.status_stale_s)
    const fed = s?.fed
    const color = web.fed_high != null && fed >= web.fed_high ? 'bad' :
      web.fed_mid != null && fed >= web.fed_mid ? 'warn' : 'ok'
    const signature = JSON.stringify([d,connected,current?.phase,fm?.floor_map_id])
    if (panel.signature !== signature) {
      panel.signature = signature
      info.replaceChildren(el('strong',{},id),el('span',{class:connected?'ok':'bad'},connected?'연결됨':'연결 끊김'),
        el('strong',{},ko(PHASES,s?.phase ?? current?.phase)),
        el('span',{class:old?'warn':'muted'},(old?'상태 수신 없음 · ':'상태 수신 ') +
          (d?.status_age_s == null ? '-' : duration(d.status_age_s)+' 전')))
      stats.replaceChildren(el('span',{},ko(STATES,s?.state)),el('span',{},'경과 ',duration(s?.t)),
        el('span',{},'구역 ',s?.zone ? zoneName(fm ?? floorWith(s.zone),s.zone) : '-'),el('span',{},'신체 단계 ',s?.stage ?? '-'),
        el('span',{class:color},'FED ',fed ?? '-',fed != null && el('progress',{value:fed,max:1,'aria-label':'FED'})))
    }
    abort.disabled = !!abort.busy || !connected || disconnected()
    close.disabled = !!close.busy || disconnected()
  }
  return panel
}

function targetControl(id, fm) {
  const output = div(), last = div(), button = btn('', press)
  const node = div('target',button,last,output)
  let label, armedUntil, timer, tracked
  function cancel() {
    clearTimeout(timer)
    armedUntil = null
    message(button,label)
    button.removeAttribute('aria-pressed')
  }
  async function press() {
    if (!armedUntil || performance.now() >= armedUntil) {
      clearTimeout(timer)
      armedUntil = performance.now() + web.confirm_window_s * 1000
      message(button,'한 번 더 눌러 확인')
      button.setAttribute('aria-pressed','true')
      timer = setTimeout(cancel,web.confirm_window_s * 1000)
      return
    }
    cancel()
    tracked = null
    const r = await command(button,output,'/staff/press','POST',{floor_map_id:fm,target_id:id})
    if (!r) return
    if (!r.routed) message(output,ko(PRESS_REASONS,r.reason),'bad')
    else {
      tracked = r.press_id
      message(output,'응답 기다리는 중','muted')
      render()
    }
  }
  node.update = item => {
    if (label !== item.label) {
      label = item.label
      cancel()
    }
    button.disabled = !!button.busy || disconnected() || !web.confirm_window_s
    if (button.disabled && armedUntil) cancel()
    const p = item.presses.find(p => p.target_id === id)
    const wait = p?.state === 'pending' && web.ackTimeout ? ' · 제한 '+web.ackTimeout+'초' : ''
    message(last,result(p)+wait,'muted')
    const sent = item.presses.find(p => p.press_id === tracked)
    if (sent) {
      message(output,'교관 · ' + result(sent),sent.state === 'applied' ? 'ok' : 'muted')
      if (sent.state !== 'pending') tracked = null
    }
  }
  return node
}

function mapCard(row) {
  const fm = row.floor_map_id, run = row.active_run
  const title = line(), history = div('history'), paired = line(), free = line()
  const details = el('details',{},el('summary',{},'버튼 없는 대상'),free)
  const panel = run && phonePanel(run.device_id,run)
  const note = div()
  const log = el(run?'div':'details',{},el(run?'strong':'summary',{},'최근 조작'),history)
  const card = el('article',{class:run?'card':'idle',tabindex:-1},title,panel,
    run && div('actions',div('',line(el('strong',{},'대신 누르기'),el('small',{},'레포트에 표시됨')),
      note,paired,details),log),!run && log)
  card.fm = fm
  card.jump = w => {
    if (w.unlock) return panel?.close
    const node = [...paired.children,...free.children].find(n => n.itemKey === w.target)
    if (node?.parentNode === free) details.open = true
    return node?.querySelector('button') ?? card
  }
  card.update = m => {
    const r = m.active_run, version = r?.floor_map_version ?? m.latest_version
    const key = versionKey(fm,version), bundle = bundles.get(key), map = bundle?.floor_map
    const labels = pairs(fm)
    const label = card.label = id => labels.find(p => p.target_id === id)?.label ?? targetName(map,id)
    const heading = m.name + ' · v' + version
    const scenario = r && bundle?.scenarios.find(s => s.id === r.scenario_id)?.title
    const subtitle = r ? [scenario || r.scenario_id,'학번 ' + r.participant_code,clock(r.started_at)+' 시작'] : ['대기 중']
    if (title.signature !== JSON.stringify([heading,subtitle])) {
      title.signature = JSON.stringify([heading,subtitle])
      title.replaceChildren(el('strong',{},heading),...subtitle.map(t => el('span',{},t)))
    }
    if (r) {
      panel.update(data.devices.find(d => d.device_id === r.device_id),map,r)
      message(note,map ? '' : failures.has(key) ? '맵 v'+version+'를 불러오지 못함' : '대상 불러오는 중…','muted')
      const items = map ? targets(map).map(id => ({id,label:label(id),presses:m.presses,
        paired:labels.some(p => p.target_id === id)})) : []
      for (const box of [paired,free])
        sync(box,items.filter(t => t.paired === (box === paired)),t => t.id,t => targetControl(t.id,fm))
      details.hidden = !free.children.length
    }
    sync(history,m.presses,p => p.press_id,() => {
      const entry = div()
      entry.update = p => message(entry,[clock(p.received_at),card.label(p.target_id),ko(SOURCES,p.source),result(p)].join(' · '),
        p.state === 'none' ? 'muted' : '')
      return entry
    })
    log.hidden = !m.presses.length
  }
  return card
}

function jump(node) {
  if (!node) return
  node.scrollIntoView({block:'center'})
  node.focus({preventScroll:true})
}

function findButton(id) {
  const find = () => [...$('buttons').tBodies].find(n => n.itemKey === id)
  if (!find()) {
    $('filter').value = ''
    renderButtons()
  }
  return find()
}

function renderWarnings() {
  const list = warnings(data.runs,data.devices,data.buttons,buttonTime,web)
  message($('count'),'경고 ' + list.length,list.length ? 'bad' : 'muted')
  sync($('alerts'),list,w => JSON.stringify(w),w => {
    const link = btn('',() => {
      const card = [...$('runs').children].find(n => n.fm === w.fm)
      if (w.button && (w.pairing || !card || !w.target)) jump(findButton(w.button)?.edit)
      else jump(card?.jump(w))
    })
    link.update = item => {
      const pair = pairs(item.fm).find(p => p.target_id === item.target)
      const prefix = [item.fm && mapName(item.fm),item.button,pair?.label ?? item.target].filter(Boolean)
      const action = item.unlock ? '맵 잠금 풀기' : item.pairing && item.button ? '짝 확인' :
        item.target && item.level === 'bad' && data.runs.some(m => m.floor_map_id === item.fm && m.active_run)
          ? '대신 누르기' : ''
      message(link,[...prefix,item.text,action].filter(Boolean).join(' · '),item.level)
    }
    return link
  })
}

const pairPath = (fm,id) => '/maps/' + enc(fm) + '/buttons/' + enc(id)
const mapChoices = () => data.maps.map(m => [m.floor_map_id,m.name + ' · v' + m.latest_version])
const pairFor = (b,fm) => b.pairs.find(p => p.floor_map_id === fm)

function editor(id, hide) {
  const select = el('select',{'aria-label':'짝을 정할 맵'})
  const target = el('select',{'aria-label':'대상'})
  const label = el('input',{'aria-label':'짝 이름',required:true,maxlength:20})
  const output = div(), save = el('button',{type:'submit'},'저장')
  const form = el('form',{},el('small',{},'짝을 바꿔도 맵 버전은 그대로입니다'),
    line(select,target,label,save,btn('취소',hide)),output)
  const current = () => data.buttons.find(b => b.button_id === id)
  function fill() {
    const map = latest(select.value)
    const pair = pairFor(current(),select.value)
    label.value = pair?.target_id === target.value ? pair.label :
      map && target.value ? targetName(map,target.value).slice(0,label.maxLength) : ''
  }
  function refresh(reset = false) {
    const fm = select.value, map = latest(fm)
    const items = map ? targets(map).map(t => {
      const count = data.buttons.filter(b => b.button_id !== id && pairFor(b,fm)?.target_id === t).length
      return [t,targetName(map,t) + (count ? ' · 버튼 '+count+'개 있음' : '')]
    }) : []
    const prev = target.value
    options(target,items)
    if (reset) {
      const pair = pairFor(current(),fm)
      target.value = items.some(([t]) => t === pair?.target_id) ? pair.target_id : items[0]?.[0] ?? ''
    }
    if (reset || prev !== target.value) fill()
    save.disabled = !!save.busy || !target.value || disconnected()
    target.disabled = !items.length
    target.title = !map ? '맵을 불러오지 못함' : ''
    const version = data.maps.find(m => m.floor_map_id === fm)?.latest_version
    if (!items.length && output.className !== 'bad') {
      const missing = failures.has(versionKey(fm,version))
      message(output,map?'대상이 없습니다':missing?'맵을 불러오지 못했습니다':'맵을 불러오는 중입니다','muted')
    }
    if (items.length && output.className === 'muted' && !save.busy) message(output,'')
  }
  select.onchange = () => {message(output,''); refresh(true)}
  target.onchange = fill
  form.open = fm => {
    options(select,mapChoices())
    if (data.maps.some(m => m.floor_map_id === fm)) select.value = fm
    message(output,'')
    refresh(true)
    select.focus()
  }
  form.update = () => {
    options(select,mapChoices())
    refresh()
  }
  form.onsubmit = async event => {
    event.preventDefault()
    const fm = select.value
    if (save.disabled || !label.value.trim()) return
    if (data.runs.some(m => m.floor_map_id === fm && m.active_run) &&
      !confirm('훈련 중입니다. 바꾸면 지금 학생의 버튼이 바로 바뀝니다')) return
    const response = await command(save,output,pairPath(fm,id),'PUT',
      {target_id:target.value,label:label.value.trim()})
    if (response?.ok) hide()
  }
  return form
}

function buttonRow(b) {
  const id = b.button_id
  const cells = Array.from({length:7},() => el('td'))
  const [identity,pairList,seen,battery,signal,pressed,actions] = cells
  const output = div(), body = el('tbody',{},el('tr',{},cells))
  const edit = btn('짝 정하기',() => body.open($('filter').value || b.pairs[0]?.floor_map_id))
  const form = editor(id,() => {extra.hidden = true; edit.focus()})
  const extra = el('tr',{hidden:true,class:'noprint'},el('td',{colspan:cells.length},form))
  body.append(extra)
  actions.className = 'noprint'
  actions.append(edit,output)
  body.edit = edit
  body.open = fm => {extra.hidden = false; form.open(fm)}
  body.update = current => {
    b = current
    const flags = signals(b,buttonTime,web)
    body.classList.toggle('just',flags.just)
    message(identity,id + (flags.just?' · 방금 눌림':''),flags.just?'highlight':'')
    sync(pairList,b.pairs,p => p.floor_map_id,p => {
      const fm = p.floor_map_id, name = el('span')
      const remove = btn('풀기',async () => {
        if (confirm(mapName(fm)+'에서 '+id+'의 짝을 풀까요?'))
          await command(remove,output,pairPath(fm,id),'DELETE')
      })
      remove.className = 'noprint'
      const pair = line(name,remove)
      pair.update = item => {
        message(name,mapName(fm)+' · '+item.label+(item.in_latest_version?'':' · 최신 버전에 없음'),
          item.in_latest_version?'':'warn')
        remove.disabled = !!remove.busy || disconnected()
      }
      return pair
    })
    if (!b.pairs.length && !pairList.textContent) pairList.prepend(el('small',{},'짝 없음'))
    if (b.pairs.length) pairList.querySelector('small')?.remove()
    const reboot = boots.get(id)?.changed
    message(seen,[ago(b.last_seen_at,buttonTime),flags.silent && '응답 없음',reboot && '다시 켜짐']
      .filter(Boolean).join(' · '),flags.silent?'bad':'')
    message(battery,b.battery_pct == null ? '-' : b.battery_pct+'%'+(flags.low?' · 배터리 낮음':''),flags.low?'warn':'')
    message(signal,(b.rssi == null?'-':b.rssi+' dBm')+' · '+(b.fw ?? '-'),'muted')
    message(pressed,b.last_press ? ago(b.last_press.received_at,buttonTime)+' · '+result(b.last_press) : '-')
    edit.disabled = !data.maps.length
    if (!extra.hidden) form.update()
  }
  return body
}

function renderInstall() {
  const selected = data.maps.some(m => m.floor_map_id === $('filter').value)
  $('install').disabled = !install && (!buttonTime || disconnected() || !selected)
  message($('install'),install ? '설치 확인 종료' : '설치 확인 시작')
  $('check').hidden = !install || $('buttons').hidden
  if ($('check').hidden) return
  const {fm,start} = install
  const {rows,unpaired,count} = installation(data.buttons,fm,start)
  message($('progress'),mapName(fm)+' · '+count+' / '+rows.length+' 확인 · '+clock(start)+' 시작')
  sync($('checks'),rows,r => r.id,() => {
    const item = el('span')
    item.update = r => message(item,r.label+' ('+r.id+') '+(r.checked?'확인됨':'미확인'),r.checked?'ok':'muted')
    return item
  })
  sync($('unpaired'),unpaired,id => id,id => btn('짝 없는 버튼 '+id+' 눌림 · 짝 정하기',() => {
    const row = findButton(id)
    row?.open(fm)
    row?.scrollIntoView({block:'center'})
  }))
}

function renderButtons() {
  const filter = $('filter')
  options(filter,[['','전체 맵'],...mapChoices(),['free','짝 없음']])
  const missing = failures.get('buttons')?.status === 404
  $('tools').hidden = $('buttons').hidden = missing
  $('mapsError').hidden = missing && failures.get('maps')?.status === 404
  const rows = sortedButtons(data.buttons,filter.value,recent,mapName)
  $('empty').hidden = missing || !buttonTime || !!rows.length
  sync($('buttons'),rows,b => b.button_id,buttonRow)
  renderInstall()
}

function render() {
  if (stopped) return
  connection()
  sync($('runs'),data.runs,m => JSON.stringify([m.floor_map_id,m.active_run?.run_id]),mapCard)
  const bound = new Set(data.runs.map(m => m.active_run?.device_id))
  const phones = data.devices.filter(d => (!d.kind || d.kind === 'phone') && !bound.has(d.device_id))
  sync($('phones'),phones,d => d.device_id,d => phonePanel(d.device_id))
  renderButtons()
  renderWarnings()
}

async function fetchBundle(fm,v,force = false) {
  const key = versionKey(fm,v)
  if ((!force && bundles.has(key)) || loading.has(key) || stopped) return
  loading.add(key)
  try {
    const bundle = await api('/maps/'+enc(fm)+'/versions/'+enc(v))
    bundles.set(key,bundle)
    failures.delete(key)
  } catch (e) {
    if (!unauthorized(e)) failures.set(key,e)
  } finally {
    loading.delete(key)
    render()
  }
}

async function read(key,path,field = key) {
  try {
    const response = await api(path)
    if (stopped) return
    failures.delete(key)
    message($(key+'Error'),'')
    data[key] = response[field] ?? []
    if (key !== 'maps' && response.server_time) serverTime = response.server_time
    if (key === 'devices') notice('smoke',data.devices.some(d => d.kind === 'smoke' && d.connected)
      ? '' : '연기 계산기가 연결되지 않았습니다')
    if (key === 'buttons') {
      buttonTime = response.server_time
      for (const b of data.buttons) {
        const old = boots.get(b.button_id)?.value
        boots.set(b.button_id,{value:b.boot,changed:old != null && b.boot != null && old !== b.boot})
      }
    }
    if (field === 'maps') for (const m of data[key])
      fetchBundle(m.floor_map_id,m.active_run?.floor_map_version ?? m.latest_version)
  } catch (e) {
    if (unauthorized(e)) return
    failures.set(key,e)
    message($(key+'Error'),e.status === 404 ? unavailable : e.message,'bad')
  }
  if (key === 'maps') render()
}

async function pollStaff() {
  if (stopped || loading.has('staff')) return
  loading.add('staff')
  try {
    await Promise.all([read('runs','/staff/runs/active','maps'),read('devices','/staff/devices'),
      read('buttons','/staff/buttons')])
    failures.delete('command')
    if (!disconnected()) lastGood = performance.now()
    render()
  } finally { loading.delete('staff') }
}

async function pollMaps() {
  if (stopped || loading.has('maps')) return
  loading.add('maps')
  try { await read('maps','/maps') }
  finally { loading.delete('maps') }
}

boot(() => {
  for (const key of ['staff_poll_s','maps_poll_s','status_stale_s','fed_mid','fed_high',
    'button_silent_s','battery_low_pct','just_pressed_s','confirm_window_s','large_scale'])
    web[key] = need('web.' + key)
  web.ackTimeout = need('buttons.ack_timeout_s')
  document.querySelector('header').hidden = $('dashboard').hidden = false
  $('reports').href = pageLink('/staff/reports')
  $('large').disabled = !web.large_scale
  $('large').setAttribute('aria-pressed',root.classList.contains('large'))
  $('large').onclick = () => $('large').setAttribute('aria-pressed',toggleLarge())
  $('filter').onchange = renderButtons
  $('sort').onclick = () => {
    recent = !recent
    $('sort').setAttribute('aria-pressed',recent)
    renderButtons()
  }
  $('install').onclick = () => {
    install = install ? null : {fm:$('filter').value,start:buttonTime}
    if (install) sessionStorage.setItem('staff.install',JSON.stringify(install))
    else sessionStorage.removeItem('staff.install')
    renderInstall()
  }
  for (const [poll,seconds] of [[pollStaff,web.staff_poll_s],[pollMaps,web.maps_poll_s]]) {
    poll()
    if (seconds) timers.push(setInterval(poll,seconds*1000))
  }
})

