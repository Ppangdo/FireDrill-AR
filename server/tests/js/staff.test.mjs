import test from 'node:test'
import assert from 'node:assert/strict'
import {readFileSync} from 'node:fs'
import {age, signals, stale, warnings, result, installation, sortedButtons}
  from '../../app/static/public/staff_logic.js'

const read = (scene,file) => JSON.parse(readFileSync(
  new URL('../web_fake/fixtures/'+scene+'/'+file+'.json',import.meta.url),'utf8'))
const web = {button_silent_s:90,battery_low_pct:20,just_pressed_s:5,status_stale_s:5}
const {maps} = read('alerts','runs_active')
const {devices} = read('alerts','devices')
const {buttons,server_time:now} = read('alerts','buttons')
const fm = maps[0].floor_map_id

test('alerts covers all warning types, distinguishes ignored reasons and links the affected target',() => {
  const list = warnings(maps,devices,buttons,now,web)
  assert.equal(list.length,11)
  for (const text of ['폰 연결 끊김','맵 잠김','폰 상태 수신 없음','버튼 응답 없음','배터리 낮음',
    'ack 안 옴','폰이 무시함 · 훈련 중 아님','폰이 무시함 · 폰의 맵에 없는 대상',
    '훈련이 거절함 · 수건 없음','넘기지 않음 · 폰 연결 끊김','넘기지 않음 · 너무 늦은 누름'])
    assert.ok(list.some(w => w.text === text),text)
  assert.equal(list.find(w => w.pairing).level,'bad')
  assert.equal(list.find(w => w.text.includes('훈련 중 아님')).level,'warn')
  assert.equal(list.find(w => w.text.startsWith('훈련이 거절함')).level,'warn')
  assert.equal(list.find(w => w.unlock).fm,fm)
  assert.equal(list.find(w => w.text === '버튼 응답 없음').target,'o_ext_corr_s')
  assert.deepEqual(warnings(read('running','runs_active').maps,read('running','devices').devices,
    read('running','buttons').buttons,now,web),[])
})

test('thresholds compare server times and preserve zero battery and null signal',() => {
  const before = seconds => new Date(Date.parse(now)-seconds*1000).toISOString()
  assert.equal(age(before(5),now),5)
  const b = {last_seen_at:before(90),battery_pct:20,last_press:{received_at:before(5)}}
  assert.deepEqual(signals(b,now,web),{silent:false,low:true,just:true})
  assert.deepEqual(signals({...b,battery_pct:0,last_seen_at:before(91)},now,web),{silent:true,low:true,just:true})
  assert.deepEqual(signals(buttons.at(-1),now,web),{silent:false,low:false,just:false})
  assert.deepEqual(signals(b,now,{}),{silent:false,low:false,just:false})
  assert.equal(stale({status_age_s:5},5),false)
  assert.equal(stale({status_age_s:6},5),true)
  assert.equal(stale({status_age_s:6},null),false)
})

test('pending stays pending and debounced or no-run signals stay quiet',() => {
  const p = maps[0].presses[0]
  for (const reason of ['debounced','no_active_run']) {
    assert.deepEqual(warnings([{...maps[0],presses:[{...p,reason}]}],[],[],now,{}).filter(w => w.press),[])
  }
  const pending = {...p,state:'pending',routed:true,reason:null}
  assert.equal(result(pending),'기다리는 중')
  assert.deepEqual(warnings([{...maps[0],active_run:null,presses:[pending,p]}],[],[],now,web),[])
  assert.equal(result({...pending,state:'rejected',ack:{reason:'future_reason'}}),'훈련이 거절함 · future_reason')
})

test('install accepts no_active_run strictly after start and reports unpaired separately',() => {
  const sample = read('install','buttons').buttons
  const press = {received_at:now,routed:false,reason:'no_active_run'}
  sample[0].last_press = press
  sample.at(-1).last_press = {...press,reason:'unpaired'}
  assert.equal(installation(sample,fm,now).count,0)
  const check = installation(sample,fm,new Date(Date.parse(now)-1000).toISOString())
  assert.equal(check.count,1)
  assert.equal(check.rows.length,3)
  assert.deepEqual(check.unpaired,['btn_free'])
})

test('button filter and recent sorting leave the response intact',() => {
  const names = id => id
  assert.equal(sortedButtons(buttons,'free',false,names)[0].button_id,'btn_free')
  assert.equal(sortedButtons(buttons,fm,false,names).length,3)
  assert.equal(sortedButtons(buttons,'',true,names)[0].button_id,'btn_alarm')
  assert.equal(buttons[0].button_id,'btn_ext')
})
