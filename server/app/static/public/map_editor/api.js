const token=new URLSearchParams(location.search).get('token')||''
async function request(path='',body,blob=false) {
  const headers={'X-Device-Token':token}
  if(typeof body==='string') headers['Content-Type']='application/json'
  const res=await fetch('/maps'+path,{headers,body,method:body?'POST':'GET',cache:'no-store',redirect:'error'})
  if(!res.ok) {
    const data=await res.json().catch(()=>({}))
    const message={401:'토큰이 맞지 않습니다. 주소를 확인하세요.',413:'묶음이나 사진이 너무 큽니다.'}[res.status]
    throw Object.assign(Error(message||data.error?.message||data.detail||'요청을 처리할 수 없습니다.'),{status:res.status,issues:data.issues})
  }
  return blob?res.blob():res.json()
}
const route=(id,v)=>'/'+encodeURIComponent(id)+'/versions'+(v==null?'':'/'+encodeURIComponent(v))
export const kit=()=>request('/authoring-kit')
export const list=async()=>(await request()).maps
export const versions=async id=>(await request(route(id))).versions
export const get=(id,v)=>request(route(id,v))
export const photo=(id,v,name)=>request(route(id,v)+'/files/'+encodeURIComponent(name),undefined,true)
export const validate=b=>request('/validate',JSON.stringify(b))
export function scan(file) {
  const data=new FormData()
  data.append('file',file)
  return request('/draft',data)
}
export function upload(bundle,photos) {
  const data=new FormData()
  data.append('bundle',JSON.stringify(bundle))
  for(const name of bundle.files) {
    if(!photos[name]) throw Error('사진을 다시 선택하세요. '+name)
    data.append('files',photos[name],name)
  }
  return request('',data)
}
