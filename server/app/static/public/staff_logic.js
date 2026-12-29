import {ko, PRESS_STATES, PRESS_REASONS, ACK_REASONS} from './labels_ko.js'

export const age = (stamp, now) => (Date.parse(now) - Date.parse(stamp)) / 1000
export const stale = (device, limit) => limit != null && device?.status_age_s != null &&
  device.status_age_s > limit

export function signals(button, now, web) {
  const {last_seen_at, last_press, battery_pct} = button
  return {
    silent: web.button_silent_s != null && age(last_seen_at, now) > web.button_silent_s,
    low: battery_pct != null && web.battery_low_pct != null && battery_pct <= web.battery_low_pct,
    just: web.just_pressed_s != null && age(last_press?.received_at, now) <= web.just_pressed_s
  }
}

export function result(press) {
  if (!press) return '-'
  const reason = press.reason ? ko(PRESS_REASONS, press.reason)
    : press.ack?.reason && ko(ACK_REASONS, press.ack.reason)
  return ko(PRESS_STATES, press.state) + (reason ? ' · ' + reason : '')
}

export function warnings(maps, devices, buttons, now, web) {
  const list = []
  const add = (level, text, link) => list.push({level, text, ...link})
  const active = new Set(maps.filter(m => m.active_run).map(m => m.floor_map_id))
  const seen = new Set()
  function checkPress(p, fm) {
    const key = fm + '/' + p.press_id
    if (seen.has(key)) return
    seen.add(key)
    const link = {fm, target:p.target_id, button:p.button_id, press:p.press_id}
    if (p.state === 'timeout') add('bad', result(p), link)
    else if (p.ack?.result === 'ignored') {
      const reason = p.ack.reason
      add(['not_training','paused'].includes(reason) ? 'warn' : 'bad', result(p),
        {...link, pairing:reason === 'unknown_target'})
    } else if (p.ack?.result === 'rejected') add('warn', result(p), link)
    else if (!p.routed && active.has(fm) &&
      ['device_offline','unpaired','too_old','ambiguous'].includes(p.reason)) add('bad', result(p), link)
  }
  for (const m of maps) {
    const fm = m.floor_map_id, run = m.active_run
    if (run) {
      const phone = devices.find(d => d.device_id === run.device_id)
      const lost = !(phone?.connected ?? run.device_connected)
      const old = stale(phone, web.status_stale_s) ||
        (phone?.status_age_s == null && web.status_stale_s != null && run.last_activity_age_s > web.status_stale_s)
      if (lost && old) add('bad', '맵 잠김', {fm, unlock:true})
      if (lost) add('bad', '폰 연결 끊김', {fm})
      if (old) add('warn', '폰 상태 수신 없음', {fm})
    }
    for (const p of m.presses ?? []) checkPress(p, fm)
  }
  for (const b of buttons) {
    const {silent, low} = signals(b, now, web)
    const button = b.button_id
    const live = b.pairs.filter(p => active.has(p.floor_map_id))
    if (silent) {
      if (!live.length) add('warn', '버튼 응답 없음', {button})
      for (const p of live) add('bad', '버튼 응답 없음',
        {button, fm:p.floor_map_id, target:p.target_id})
    }
    if (low) add('warn', '배터리 낮음', {button})
    // Unrouted signals can be absent from a map's history (e.g. ambiguous).
    if (b.last_press?.routed === false) {
      for (const p of live) checkPress(b.last_press, p.floor_map_id)
    }
  }
  return list.sort((a,b) => a.level.localeCompare(b.level))
}

export function installation(buttons, fm, start) {
  const rows = [], unpaired = []
  for (const b of buttons) {
    const pair = b.pairs.find(p => p.floor_map_id === fm)
    const checked = Date.parse(b.last_press?.received_at) > Date.parse(start)
    if (pair) rows.push({id:b.button_id, label:pair.label, checked})
    else if (!b.pairs.length && checked) unpaired.push(b.button_id)
  }
  rows.sort((a,b) => a.label.localeCompare(b.label,'ko'))
  return {rows, unpaired, count:rows.filter(r => r.checked).length}
}

export function sortedButtons(buttons, filter, recent, mapName) {
  const key = b => b.pairs.filter(p => !filter || p.floor_map_id === filter)
    .map(p => mapName(p.floor_map_id) + ' ' + p.label).sort((a,b) => a.localeCompare(b,'ko'))[0]
  const stamp = b => Date.parse(b.last_press?.received_at) || 0
  return buttons.filter(b => !filter || (filter === 'free' ? !b.pairs.length :
    b.pairs.some(p => p.floor_map_id === filter))).sort((a,b) => {
      if (recent && stamp(a) !== stamp(b)) return stamp(b) - stamp(a)
      return Number(!a.pairs.length) - Number(!b.pairs.length) ||
        (key(a) ?? '').localeCompare(key(b) ?? '', 'ko') || a.button_id.localeCompare(b.button_id)
    })
}
