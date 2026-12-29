const numeric = new Intl.Collator('ko', {numeric:true})
export function classKey(code) {
  return /^([1-9]\d?-[1-9]\d?)-[1-9]\d?$/.exec(code)?.[1] ?? 'other'
}

export function className(key) {
  const [grade, room] = key.split('-')
  return key === 'other' ? '기타' : grade+'학년 '+room+'반'
}

function groups(rows, key) {
  const byKey = new Map()
  for (const row of rows) {
    const id = key(row)
    if (!byKey.has(id)) byKey.set(id, [])
    byKey.get(id).push(row)
  }
  return [...byKey].sort(([a],[b])=>numeric.compare(a,b))
}

export function students(rows, key) {
  return groups(rows.filter(r=>classKey(r.participant_code)===key), r=>r.participant_code)
    .map(([code,runs])=>({code,runs:runs.sort((a,b)=>Date.parse(b.started_at)-Date.parse(a.started_at))}))
}

export function classes(rows) {
  return groups(rows, r=>classKey(r.participant_code)).map(([key,list])=>({
    key, count:new Set(list.map(r=>r.participant_code)).size, runs:list.length,
    last:list.reduce((a,b)=>Date.parse(a.started_at)>Date.parse(b.started_at)?a:b).started_at
  }))
}

export function dateRange(today, days) {
  if (days == null) return {}
  const start = new Date(today)
  start.setDate(start.getDate()-days)
  const date = d=>[d.getFullYear(),String(d.getMonth()+1).padStart(2,'0'),String(d.getDate()).padStart(2,'0')].join('-')
  return {from:date(start),to:date(today)}
}

export function query(filters, key, basis) {
  const q = new URLSearchParams()
  if (key && key!=='other') q.set('participant',key+'-')
  if (filters.floor_map_id) q.set('floor_map_id',filters.floor_map_id)
  if (filters.from) q.set('from',new Date(filters.from+'T00:00').toISOString())
  if (filters.to) {
    const end = new Date(filters.to+'T00:00')
    end.setDate(end.getDate()+1)
    end.setMilliseconds(-1)
    q.set('to',end.toISOString().replace('.999Z','.999999Z'))
  }
  if (basis) q.set('basis',basis)
  return q.toString()
}

export function matches(row, filter) {
  if (!filter) return true
  if (filter.outcome) return row.outcome===filter.outcome
  return row.outcome!=='aborted' && row.grades?.[filter.id]===filter.grade
}
