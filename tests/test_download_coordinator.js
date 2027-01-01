// Runs against two real desktop coordinator pipes, without network or game data.
const assert = require('node:assert/strict')
const core = require('../scripts/runtime/download-core')

async function connect(runId) {
  const job = {protocol:1,runId}
  const controller = new AbortController()
  const client = core.connectCoordinator(job, controller)
  await client.ask({op:'hello',...job}, controller.signal)
  return {...client, take:(signal=controller.signal)=>client.ask({op:'take'},signal)}
}

async function main() {
  const formal = await connect(process.argv[2]), pre = await connect(process.argv[3])
  const a = await Promise.all(Array.from({length:4},()=>formal.take()))
  const b = await Promise.all([pre.take(),pre.take()])
  const stop = new AbortController()
  const pending = pre.take(stop.signal)
  let granted = false
  const seventh = pre.take().then(g=>{granted=true;return g})
  await new Promise(resolve=>setTimeout(resolve,100))
  assert.equal(granted,false)
  stop.abort()
  await assert.rejects(pending,/paused/)
  formal.release(a.pop().id)
  b.push(await seventh)
  for (const m of a) formal.release(m.id)
  for (const m of b) pre.release(m.id)
  const signal = new AbortController().signal
  const space = (worker,bytes)=>worker.ask({op:'space',volume:'test',bytes},signal)
  const disk = require('fs').statfsSync(process.cwd())
  const amount = Math.floor(disk.bavail * disk.bsize * 0.7)
  await space(formal,amount)
  await assert.rejects(space(pre,amount),/space/)
  await space(formal,0)
  await space(pre,amount)
  await space(pre,0)
  const take = (worker, host) => worker.ask({op:'take',host,origins:['a','b']},signal)
  const first = await take(formal,'a')
  formal.release(first.id,{retryAfterMs:10000})
  const barrier = await take(formal,'b')
  assert.equal(barrier.waitMs,0)
  assert((await take(pre,'a')).waitMs>0)
  formal.release(barrier.id,{retryAfterMs:20000,isRateLimit:true})
  assert((await take(formal,'a')).service)
  assert((await take(pre,'b')).service)
  const independent = await pre.take()
  assert.equal(independent.waitMs,0)
  pre.release(independent.id)
  formal.close()
  pre.close()
}
main().catch(err=>{console.error(err);process.exit(1)})
