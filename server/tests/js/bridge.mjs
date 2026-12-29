import {readFileSync} from 'node:fs'
import {draw} from './draw.mjs'
import {exportBundle,reopen} from '../../app/static/public/map_editor/model.js'

const {kit,bundle}=JSON.parse(readFileSync(0,'utf8'))
process.stdout.write(JSON.stringify(exportBundle(bundle?reopen(bundle,kit):draw(kit).work,kit)))
