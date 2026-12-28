// Dispositivos de mentira para ver o painel funcionando: node teste/simular.js [porta]
import mqtt from 'mqtt'
const url = `mqtt://127.0.0.1:${process.argv[2] ?? 1883}`
const op = id => ({ clientId: id, reconnectPeriod: 2000, will: { topic: `casa/${id}/status`, payload: 'offline', qos: 1, retain: true } })
const sala = mqtt.connect(url, op('esp-sala'))
const gel = mqtt.connect(url, { ...op('geladeira'), protocolVersion: 5 })
for (const c of [sala, gel]) c.on('error', e => console.error(e.message || e.code))
sala.on('connect', () => { sala.publish('casa/esp-sala/status', 'online', { qos: 1, retain: true }); sala.subscribe('casa/sala/rele/+/set', { qos: 1 }) })
sala.on('message', (t, p) => sala.publish(t.replace('/set', ''), p, { retain: true }))
gel.on('connect', () => gel.publish('casa/geladeira/status', 'online', { qos: 1, retain: true }))
let k = 0
setInterval(() => {
  k++
  if (sala.connected) sala.publish('casa/sala/temperatura', (22 + Math.sin(k / 9)).toFixed(2))
  if (gel.connected && k % 3 === 0) gel.publish('casa/geladeira/estado', JSON.stringify({ freezer: -18.4, refrigerador: 4.1, porta: false, reles: [1, 0, 0] }), { qos: 1 })
  if (gel.connected && k % 5 === 0) gel.publish('casa/geladeira/quadro', Buffer.from([0xaa, 0x55, 0, k & 255, 0xff, 0x10]))
}, 1000)
