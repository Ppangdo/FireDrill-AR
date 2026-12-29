// Words only. Item names and guidelines come from the server (items_meta).
export const OUTCOMES={escaped:'탈출 성공',rescued:'구조됨',failed:'실패',timeout:'시간 초과',aborted:'중단'}
export const GRADES={good:'좋음',normal:'보통',poor:'미흡',na:'해당 없음'}
export const KINDS={towel:'수건',extinguisher:'소화기',phone:'휴대폰',document:'서류',bag:'가방',alarm:'화재경보기',
  faucet:'수도꼭지',elevator_button:'엘리베이터 버튼',window:'창문'}
export const ZONES={room:'방',corridor:'복도',stair:'계단',elevator_lobby:'엘리베이터 홀',exit:'출구',refuge:'대피 공간',unknown:'미지정'}
export const EDGES={door:'문',opening:'통로',stair:'계단'}
export const PHASES={align:'맵 정렬',student:'학번 입력',put_on:'착용',lens_fit:'렌즈 맞춤',standing:'서기 확인',door_check:'문 확인',
  briefing:'브리핑',training:'훈련 중',abort_confirm:'중단 확인',tracking_hold:'추적 끊김, 멈춤',end:'끝'}
export const STATES={Boot:'준비',Calibration:'맞춤',Tutorial:'연습',PreFire:'화재 전',Fire:'화재',Ending:'마무리',Report:'레포트',Aborted:'중단됨'}
export const PRESS_STATES={none:'넘기지 않음',pending:'기다리는 중',timeout:'ack 안 옴',applied:'반영됨',ignored:'폰이 무시함',rejected:'훈련이 거절함'}
export const PRESS_REASONS={unpaired:'짝 없음',no_active_run:'진행 중인 훈련 없음',debounced:'연타로 무시됨',device_offline:'폰 연결 끊김',
  too_old:'너무 늦은 누름',ambiguous:'여러 맵에서 훈련 중이라 정할 수 없음'}
export const ACK_REASONS={not_training:'훈련 중 아님',paused:'멈춘 상태',other_run:'다른 훈련',unknown_target:'폰의 맵에 없는 대상',
  duplicate:'같은 누름이 두 번 옴',wrong_target:'쓸 수 없는 대상',already_done:'이미 함',no_towel:'수건 없음',
  hold_too_short:'누른 시간이 짧음',too_far:'너무 멂',extinguisher_empty:'소화기를 다 씀'}
export const SOURCES={button:'버튼',staff:'교관'}
export const ABORT_BY={trainee:'학생',staff:'교관',system:'시스템'}
export const ABORT_REASONS={trainee_request:'학생이 요청',staff_request:'교관이 요청',network:'통신 끊김',tracking_lost:'추적 상실'}
export const CLOSED_BY={stale:'신호가 끊겨 서버가 닫음',replaced:'같은 폰이 새 훈련을 시작해 닫힘',staff:'교관이 맵 잠금을 풀어 닫힘'}
export const CHECKS={match:'서버 재계산과 같음',mismatch:'서버 재계산과 다름',missing_events:'서버에 이벤트가 다 오지 않아 비교하지 못함',
  error:'서버 재계산 오류',pending:'서버 재계산 중'}
export const CHECKS_SHORT={mismatch:'서버 재계산 다름',missing_events:'서버 기록 모자람',error:'서버 재계산 오류',pending:'서버 재계산 중'}
export const EVENTS={ALARM_PRESSED:'화재경보기 누름',ELEVATOR_CALL:'엘리베이터 부름',PICKUP:'물건 집음',USE:'물건 사용',
  TOWEL_EQUIP:'수건으로 입 막음',TOWEL_WET:'수건 적심',HANDLE_CHECK:'문 손잡이 확인',EXTINGUISH:'소화기 분사'}
export const EVIDENCE={delay_s:'지연(초)',calls:'부른 횟수',checked:'확인한 문',opened:'연 문',hot_opened:'뜨거운데 연 문',
  towel:'수건',low_ratio:'자세 낮춘 비율',samples:'연기 속 기록 수',items:'챙긴 물건',count:'개수',helped:'도운 사람',total:'전체 인원'}
export const TOWELS={wet:'젖은 수건',dry:'마른 수건',none:'없음'}
// An unknown word is shown as it is, never dropped.
export const ko=(table,key)=>key===null||key===undefined?'-':Object.hasOwn(table,key)?table[key]:String(key)
