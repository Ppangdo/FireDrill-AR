import test from 'node:test'
import assert from 'node:assert/strict'
import {readFileSync} from 'node:fs'
import * as m from '../../app/static/public/map_editor/model.js'
import * as g from '../../app/static/public/map_editor/geom.js'
import {draw} from './draw.mjs'

const read=path=>JSON.parse(readFileSync(new URL('../../../'+path,import.meta.url),'utf8'))
const sample=key=>read('contracts/examples/floor_map_draft.min.'+key+'.json')
const {kit,schemas}=read('server/app/static/public/map_editor/fake.json')

test('템플릿의 다른 방 문 사건은 복제하지 않는다',()=>{
  const other=structuredClone(kit)
  const graph=read('unity/Assets/FireDrill/Config/zone_graph.json')
  const origin=other.scenario_template.fire.origin_zone
  const door=graph.edges.find(e=>e.type==='door'&&![e.from,e.to].includes(origin))
  other.scenario_template.door_events.push({edge:door.id,action:'close',at_s:1})
  assert.deepEqual(draw(other).work.scenarios[0].door_events,draw(kit).work.scenarios[0].door_events)
})

test('기준 구현과 같은 묶음 및 역변환',()=>{
  const expected=sample('bundle')
  assert.deepEqual(m.exportBundle(sample('edited'),kit),expected)
  assert.deepEqual(m.exportBundle(m.reopen(expected,kit),kit),expected)
  const demo={schema_version:1,name:'본관',floor_map:read('contracts/examples/floor_map.demo_3f.json'),files:[],scenarios:[kit.scenario_template]}
  assert.deepEqual(m.exportBundle(m.reopen(demo,kit),kit),demo)
})
test('손으로 그리기, 취소, 다시 하기',()=>{
  const h=draw(kit), b=m.exportBundle(h.work,kit)
  assert.equal(b.editor_state.draft.corners.length,6)
  assert.equal(b.floor_map.edges[0].to,'z_scan_2')
  assert.equal(b.scenarios[0].door_events.length,1)
  assert.deepEqual(m.exportBundle(m.reopen(b,kit),kit),b)
  h.undo()
  assert.equal(h.work.floor_map.edges.length,0)
  h.redo()
  assert.deepEqual(m.exportBundle(h.work,kit),b)
  h.edit(w=>w.floor_map.edges[0].type='opening')
  assert.deepEqual(h.work.scenarios[0].door_events,[])
})
test('복도 분할, 합치기, 출구',()=>{
  const w=m.create(kit),fm=w.floor_map
  const a=m.zone(w,kit,g.rectangle(0,0,12,3),'corridor')
  const [line]=g.proposals(a,[],kit.settings.editor)
  const b=m.split(w,kit,a,...line)
  assert.equal(fm.edges[0].type,'opening')
  assert.equal(g.area(b.polygon),18)
  m.merge(w,a,b)
  assert.equal(g.area(a.polygon),36)
  assert.equal(fm.edges.length,0)
  const door=m.wallEdge(w,kit,[12,2],1,'door')
  const exit=m.exitZone(w,kit,door)
  assert.equal(door.to,exit.id)
  assert.equal(g.area(exit.polygon),1.5)
  assert.ok(g.inside(exit.polygon,[13,2]))
})
test('같은 모서리와 구역 밖 배치 거절',()=>{
  const w=draw(kit).work
  assert.throws(()=>m.anchor(w,kit,'B','c_1'))
  assert.throws(()=>m.place(w,kit,'fire',[-1,-1]))
})

test('시험 모드는 저장 전 계약 스키마를 사용한다',async()=>{
  const {matches}=await import('../../app/static/public/map_editor/api_fake.js')
  const b=sample('bundle')
  assert.ok(matches(b.floor_map,schemas.floor_map))
  assert.ok(matches(b.scenarios[0],schemas.scenario))
  b.floor_map.edges[0].handle=null
  b.scenarios[0].door_events[0].action='invalid'
  assert.equal(matches(b.floor_map,schemas.floor_map),false)
  assert.equal(matches(b.scenarios[0],schemas.scenario),false)
})
test('스캔 후보 고정, 수동 후보 갱신, 삭제 시 참조 정리',()=>{
  const draft=read('contracts/examples/floor_map_draft.min.json')
  const scan=new m.History(m.create(kit,draft),kit)
  scan.edit(w=>m.zone(w,kit,g.rectangle(13,0,2,2)))
  assert.deepEqual(scan.work.editor_state.draft.corners,draft.corners)
  const h=draw(kit)
  h.edit(w=>{
    m.place(w,kit,'towel',[2,1])
    m.place(w,kit,'npc_minji',[3,2])
  })
  assert.equal(h.work.floor_map.objects[0].pos[1],kit.settings.editor.object_default_y_m.towel)
  assert.equal(h.work.scenarios[0].npcs[0].home_zone,'z_scan_1')
  h.edit(w=>m.remove(w,'z_scan_1'))
  const {floor_map:fm,scenarios:[s],editor_state:state}=h.work
  assert.equal(state.draft.corners.length,4)
  assert.equal(state.anchor_corners.A,undefined)
  assert.equal(fm.edges.length+fm.objects.length+fm.npcs.length+s.npcs.length,0)
  assert.equal(fm.fire,null)
  assert.equal(s.player_spawn,undefined)
})
test('기준점에서 높이 차를 제한하고 역변환의 정밀도를 유지한다',()=>{
  const h=draw(kit),frame=m.basis(h.work,kit)
  const p=[1.1234567,2,3.456789]
  const inv=frame.point(p,true)
  assert.deepEqual(frame.point(inv),p.map(frame.round))
  assert.notEqual(inv[0],frame.round(inv[0]))
  const w=structuredClone(h.work)
  w.editor_state.draft.corners[2].pos[1]=kit.settings.editor.anchor_level_tol_m+1
  assert.throws(()=>m.basis(w,kit))
})
test('자동 분할선은 문 밖으로 이동한다',()=>{
  const zone={id:'z_scan_1',polygon:g.rectangle(0,0,12,3)}
  const door={from:zone.id,to:null,type:'door',jamb_left:[5,0,0],jamb_right:[7,0,0]}
  const [[a]]=g.proposals(zone,[door],kit.settings.editor)
  assert.equal(a[0],7+kit.settings.editor.snap_m)
})
test('꼭짓점 치수를 고쳐도 A·B 선택이 남는다',()=>{
  const h=new m.History(m.create(kit),kit)
  h.edit(w=>m.zone(w,kit,g.rectangle(0,0,8,3),'corridor'))
  h.edit(w=>m.zone(w,kit,g.rectangle(0,3,8,7)))
  const at=p=>h.work.editor_state.draft.corners.find(c=>String(g.flat(c.pos))===String(p))?.id
  const a=at([0,3]),b=at([0,10])
  h.edit(w=>m.anchor(w,kit,'A',a))
  h.edit(w=>m.anchor(w,kit,'B',b))
  h.edit(w=>w.floor_map.zones[1].polygon=g.rectangle(0,3,8,6.5))
  assert.deepEqual(h.work.editor_state.anchor_corners,{A:a,B:b})
  assert.equal(m.basis(h.work,kit).L,6.5)
  assert.equal(h.work.editor_state.draft.corners.length,6)
  // The corridor still has a corner at A, so A stays there when only the room moves.
  h.edit(w=>w.floor_map.zones[1].polygon=g.rectangle(0.5,3,7.5,6.5))
  assert.equal(at([0,3]),a)
  assert.equal(new Set(h.work.editor_state.draft.corners.map(c=>c.id)).size,h.work.editor_state.draft.corners.length)
})
test('새 문의 위 높이는 천장이 아니라 문 높이다',()=>{
  const w=m.create(kit)
  m.zone(w,kit,g.rectangle(0,0,8,3),'corridor')
  assert.equal(m.wallEdge(w,kit,[4,3],0.9,'door').top_y,kit.settings.editor.default_door_h_m)
})
