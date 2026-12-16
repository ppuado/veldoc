const el = id => document.getElementById(id)
const report = message => el('status').textContent = message
const fields = {temperature:'Temperature',topP:'Top P',topK:'Top K',maxTokens:'Maximum tokens',context:'Context',repetitionPenalty:'Repetition penalty'}
async function action(f) {
    document.querySelectorAll('button,select,input').forEach(x=>x.disabled=true)
    report('Working…')
    try { report(await f()) }
    catch(e) {
        try { await refresh() } catch {}
        report(e.message)
    }
    finally { document.querySelectorAll('button,select,input').forEach(x=>x.disabled=false) }
}
async function refresh(verify=false) {
    const data = await loadChoices(await modelApi(verify?'/models/validate':'/models',verify?'POST':'GET'))
    el('generation').replaceChildren()
    for (const [id,name] of Object.entries(fields)) {
        const label = document.createElement('label'),input = document.createElement('input')
        label.textContent = name
        input.type='number'
        input.step='any'
        input.id=id
        input.value=selection.generation[id]
        label.append(input)
        el('generation').append(label)
    }
    el('inventory').replaceChildren()
    el('resident').textContent = 'Server CPU resident · '+(data.loaded || 'none')+' · Defaults · '+data.defaults.language+' / '+data.defaults.provider+' / '+data.defaults.speech
    for (const state of data.models) {
        const m = state.model, details = document.createElement('details'), summary = document.createElement('summary')
        const sizes = n => (n/1048576).toFixed(1)
        const providers = Object.values(state.providers)
        const status = providers.map(x=>x.provider+' · '+x.status).join(' / ')
        summary.textContent = m.name+' · '+sizes(state.installedBytes)+' of '+sizes(state.bytes)+' MiB · '+status
        details.append(summary)
        const fix = !state.enabled ? 'Administrator approval required. Enable CodeAssistant:AllowBrowserInference only for authorised use.' :
            !state.installed ? 'Run .\\scripts\\Download-Models.ps1 -Model '+m.id+' on the laptop, transfer, then refresh.' :
            'Load to test compatibility. If loading fails check SHA256 and available memory.'
        for (const line of [m.description,...state.directories,...state.dependencies,m.family+' · '+m.format,
            'Model context '+m.context+' · '+m.template,m.license,m.source,fix,
            ...providers.map(x=>x.failure).filter(Boolean),...state.issues,...m.files.map(f=>f.name)]) {
            const row=document.createElement('div')
            row.textContent=line
            details.append(row)
        }
        el('inventory').append(details)
    }
    return data.error || 'Inventory refreshed. Expand a model for details.'
}
function settings() {
    const g = Object.fromEntries(Object.keys(fields).map(k=>[k,el(k).valueAsNumber]))
    if (!Object.values(g).every(Number.isFinite) || g.temperature<0 || g.temperature>2 || g.topP<=0 || g.topP>1 ||
        !Number.isInteger(g.topK) || g.topK<0 || g.topK>200 || !Number.isInteger(g.context) || g.context<1024 || g.context>8192 ||
        !Number.isInteger(g.maxTokens) || g.maxTokens<1 || g.maxTokens>2048 || g.maxTokens>=g.context ||
        g.repetitionPenalty<.5 || g.repetitionPenalty>2) throw new Error('Check generation values. Context 1024–8192, output 1–2048 and less than context.')
    selection.generation = g
    remember()
}
el('verify').onclick=()=>action(()=>refresh(true))
el('refresh').onclick=()=>action(()=>refresh())
el('use').onclick=()=>action(()=>{ settings(); return 'Active in this tab. Return to Chat to use these settings.' })
el('defaults').onclick=()=>action(async()=>{
    settings()
    await modelApi('/models/defaults','PUT',selection)
    await refresh()
    return 'Defaults saved for your account.'
})
el('load').onclick=()=>action(async()=>{
    settings()
    if (!el('languageChoice').value) throw new Error('Choose an installed model first.')
    if (selection.provider !== 'cpu') {
        const message = await browserRun({selection,input:''},null,report)
        await refresh()
        return message
    }
    await modelApi('/models/load','POST',selection)
    await refresh()
    return 'Loaded on server CPU.'
})
el('loadSpeech').onclick=()=>action(async()=>{
    if (!inventory.speech) throw new Error('No installed speech model.')
    speechWorker ??= new Worker('/transcribe.js',{type:'module'})
    const result = await new Promise((resolve,reject)=>{
        const key = selection.speech+'/wasm'
        const fail = () => {
            runtimeResult(key,'Speech model failed to load. Check the runtime files and available memory.')
            speechWorker.terminate()
            speechWorker = null
            reject(new Error(runtimeIssue(key)))
        }
        speechWorker.onmessage=({data})=>{
            if (data.progress) return report(data.progress)
            if (data.error) return fail()
            runtimeResult(key,null)
            resolve('Speech model ready in this tab.')
        }
        speechWorker.onerror=fail
        speechWorker.postMessage({model:speechName()})
    })
    await refresh()
    return result
})
el('unload').onclick=()=>action(async()=>{
    readyWorkers.clear()
    unloadBrowser()
    speechWorker?.terminate()
    speechWorker = null
    await modelApi('/models/unload','POST')
    await refresh()
    return 'Unloaded server model and local workers.'
})
document.addEventListener('modelchange',()=>report('Model selection active in this tab.'))
action(()=>refresh())
