import test from 'node:test'
import assert from 'node:assert/strict'
import {classes, classKey, className, dateRange, matches, query, students} from '../../app/static/public/reports_logic.js'
import {nearest, position, project, splitPath} from '../../app/static/public/mapview.js'

const run=(participant_code,day)=>({participant_code,started_at:'2026-12-'+day+'T00:00:00Z'})
const rows=[run('2-10-1',18),run('2-1-10',19),run('2-1-2',15),run('<b>x</b>',16),run('2-1-2',20)]

test('class keys keep numeric order and isolate malformed codes',()=>{
  assert.deepEqual(classes(rows).map(c=>c.key),['2-1','2-10','other'])
  assert.equal(className('2-1'),'2학년 1반')
  assert.equal(className(classKey('2-1-')),'기타')
  assert.equal(students(rows,'other')[0].code,'<b>x</b>')
  assert.equal(classes(rows)[0].count,2)
  assert.equal(classes(rows)[0].runs,3)
  assert.equal(classes(rows)[0].last,rows[4].started_at)
})

test('students sort numerically and attempts newest first without mutating input',()=>{
  const list=students(rows,'2-1')
  assert.deepEqual(list.map(s=>s.code),['2-1-2','2-1-10'])
  assert.deepEqual(list[0].runs,[rows[4],rows[2]])
  assert.equal(rows[0].participant_code,'2-10-1')
})

test('participant prefix has a closing dash and empty filters are omitted',()=>{
  assert.equal(query({},'2-1'),'participant=2-1-')
  assert.equal(query({},'other'),'')
  const q=new URLSearchParams(query({floor_map_id:'fm_demo'},'2-10','all'))
  assert.equal(q.get('participant'),'2-10-')
  assert.equal(q.get('floor_map_id'),'fm_demo')
  assert.equal(q.get('basis'),'all')
})

test('calendar boundaries include the last local day and support missing default days',()=>{
  const today=new Date(2026,0,1)
  assert.deepEqual(dateRange(today,null),{})
  const dates=dateRange(today,2)
  assert.deepEqual(dates,{from:'2025-12-30',to:'2026-01-01'})
  const q=new URLSearchParams(query(dates))
  assert.equal(Date.parse(q.get('from')),+new Date(2025,11,30))
  assert.equal(Date.parse(q.get('to')),+new Date(2026,0,2)-1)
})

test('grade filtering uses supplied grades and excludes interrupted attempts',()=>{
  const filter={id:'door_check',grade:'poor'}
  const row={outcome:'failed',grades:{door_check:'poor'}}
  assert.ok(matches(row,filter))
  assert.ok(!matches({grades:null},filter))
  assert.ok(!matches({...row,outcome:'aborted'},filter))
  assert.ok(matches({outcome:'aborted'},{outcome:'aborted'}))
})

test('projection keeps aspect ratio, margins, +X right and +Z up',()=>{
  const xy=project([[-1,0],[7,8]],1,100,100)
  assert.deepEqual(xy([-1,0]),[10,90])
  assert.deepEqual(xy([7,8]),[90,10])
  assert.deepEqual(project([[1,1]],0,100,80)([1,1]),[50,40])
})

const path=[[0,0,0,'a'],[3,3,0,'b'],[7,7,0,'b']]
test('only a gap strictly larger than the configured interval breaks a line',()=>{
  assert.deepEqual(splitPath(path,3),[path.slice(0,2),path.slice(2)])
  assert.equal(splitPath(path,null).length,path.length)
  assert.deepEqual(splitPath([],3),[])
})

test('replay interpolates along a segment and hides the cursor inside gaps',()=>{
  assert.deepEqual(position(path,1,3),[1,1,0,'a'])
  assert.equal(position(path,4,3),null)
  assert.equal(position(path,7,3),path[2])
  assert.equal(nearest(path,6),path[2])
  assert.equal(nearest(path,1.5),path[0])
  assert.equal(nearest([],1),undefined)
})
