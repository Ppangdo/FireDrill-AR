import * as m from '../../app/static/public/map_editor/model.js'
import {rectangle} from '../../app/static/public/map_editor/geom.js'

export function draw(kit) {
  const h=new m.History(m.create(kit),kit)
  h.edit(w=>{
    w.name='테스트 층'
    Object.assign(w.floor_map,{building_id:'school',floor_map_id:'fm_school_1f'})
    m.zone(w,kit,rectangle(0,0,6,4))
    m.zone(w,kit,rectangle(6,0,3,4),'exit')
  })
  h.edit(w=>{
    m.anchor(w,kit,'A','c_1')
    m.anchor(w,kit,'B','c_3')
    const e=m.wallEdge(w,kit,[6,2],1,'door')
    m.handle(e,kit,true)
    m.place(w,kit,'spawn',[1,1],90)
    m.place(w,kit,'fire',[3,3])
  })
  return h
}
