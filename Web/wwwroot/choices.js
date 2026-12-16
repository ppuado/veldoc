let selection, inventory, aiWorker, speechWorker, modelToken
async function modelApi(route,method='GET',data) {
    if (method !== 'GET' && !modelToken) modelToken = (await modelApi('/workspaces')).csrf
    const result = await fetch('/api/v1'+route,{method,headers:{'Content-Type':'application/json','X-CSRF':modelToken || ''},body:JSON.stringify(data)})
    if (!result.ok) throw new Error(({400:'Invalid model settings.',403:'Processing disabled by administrator.',
        429:'Server busy. Wait for the current request.',503:'Load failed. Verify checksums and available memory.'})[result.status] || 'Model request failed.')
    return result.json()
}
function remember() {
    try { sessionStorage.setItem('modelSelection', JSON.stringify(selection)) } catch {}
}
function chosen(id) { return inventory.models.find(m => m.model.id === id) }
function selectSpeech() {
    const choice = document.getElementById('speechChoice')
    if (choice?.value) selection.speech = choice.value
    return chosen(selection.speech)
}
function speechName() { return selectSpeech()?.model.directory.split('/').pop() }
function currentLanguage() { return chosen(selection.language)?.model.name || 'Language model' }
// Record failures per browser/provider, without storing prompts or source text.
const runtimeIssues = new Map()
const readyWorkers = new Set()
function runtimeResult(key,error) {
    if (error) readyWorkers.delete(key)
    else readyWorkers.add(key)
    if (error) runtimeIssues.set(key,error)
    else runtimeIssues.delete(key)
    try {
        if (error) sessionStorage.setItem('runtime:'+key,error)
        else sessionStorage.removeItem('runtime:'+key)
    } catch {}
}
function runtimeIssue(key) {
    try { return sessionStorage.getItem('runtime:'+key) || runtimeIssues.get(key) } catch { return runtimeIssues.get(key) }
}
function capability(info,p,gpu) {
    if (!info.enabled) return 'Admin disabled'
    if (!info.installed) return info.status
    if (p==='cpu') return ''
    if (!isSecureContext || typeof Worker==='undefined' || typeof WebAssembly==='undefined' || !WebAssembly.validate(
        new Uint8Array([0,97,115,109,1,0,0,0]))) return 'Unsupported browser'
    if (p==='webgpu' && !gpu) return 'WebGPU unavailable'
    if (p==='webgpu' && info.model.format==='Q4F16' && !gpu.features.has('shader-f16'))
        return 'Requires WebGPU shader-f16'
    if (p==='webgpu' && Math.min(gpu.limits.maxBufferSize,gpu.limits.maxStorageBufferBindingSize) < info.model.minimumBufferBytes)
        return 'Insufficient GPU buffer capacity'
    if (info.model.purpose==='browser' && navigator.deviceMemory < 4) return 'Insufficient memory'
    return ''
}
async function loadChoices(data) {
    inventory = data
    let last
    try { last = JSON.parse(sessionStorage.getItem('modelSelection')) } catch {}
    selection = {...data.defaults,...last}
    const speech = document.getElementById('speechChoice'), language = document.getElementById('languageChoice')
    speech.replaceChildren()
    language?.replaceChildren()
    let gpu = false
    if (data.browserAllowed && data.models.some(x=>x.model.purpose==='browser' && x.installed)) {
        try { gpu = await navigator.gpu?.requestAdapter() } catch {}
    }
    for (const info of data.models) {
        const m = info.model
        for (const p of m.providers) {
            const dictation = m.purpose === 'speech'
            const target = dictation ? speech : language
            if (!target) continue
            const provider = {cpu:'Server CPU',webgpu:'Browser WebGPU',wasm:'Browser WASM'}[p]
            const problem = capability(info,p,gpu)
            const key = m.id+'/'+p
            const failure = p==='cpu' ? (data.failed===m.id && data.error) : runtimeIssue(key)
            const status = problem || (failure ? 'Runtime failed · retry' :
                (p==='cpu' && data.loaded===m.id) || readyWorkers.has(key) ? 'Ready' : info.status)
            info.providers ??= {}
            info.providers[p] = {provider,problem,status,failure}
            const option = new Option(m.name + (dictation ? '' : ' · ' + provider) + ' · ' + status,
                dictation ? m.id : key)
            option.disabled = !!problem
            target.add(option)
        }
    }
    function init(selector,value,allow) {
        if (!selector) return false
        const options = [...selector.options].filter(o=>!o.disabled)
        const selected = options.find(o=>o.value===value) || options.find(allow)
        if (!selected) selector.add(new Option('Select an available model',''),0)
        selector.value = selected?.value || ''
        return !!selected
    }
    data.speech = init(speech,selection.speech,()=>true)
    if (language) {
        data.chat = init(language,selection.language+'/'+selection.provider,o=>o.value.endsWith('/cpu'))
        if (data.chat) [selection.language,selection.provider] = language.value.split('/')
        language.onchange = async () => {
            if (!language.value) return
            const previous = selection
            const [model, provider] = language.value.split('/')
            language.disabled = true
            try {
                if (model !== previous.language || provider !== previous.provider) await modelApi('/models/unload','POST')
                unloadBrowser()
                selection = {...selection,language:model,provider}
                data.chat = true
                remember()
                document.dispatchEvent(new Event('modelchange'))
            } catch (error) {
                language.value = previous.language+'/'+previous.provider
                document.getElementById('status').textContent = error.message
            } finally { language.disabled = false }
        }
    }
    selectSpeech()
    speech.onchange = () => {
        readyWorkers.delete(selection.speech+'/wasm')
        speechWorker?.terminate()
        speechWorker = null
        selectSpeech()
        remember()
        document.dispatchEvent(new Event('modelchange'))
    }
    return data
}

let workerKey
function unloadBrowser() {
    readyWorkers.delete(workerKey)
    workerKey = null
    aiWorker?.terminate()
    aiWorker = null
}
function browserRun(plan,signal,report,expected = selection,notify) {
    if (!inventory.browserAllowed || plan.selection.language !== expected.language ||
        plan.selection.provider !== expected.provider || expected.provider === 'cpu')
        throw new Error('Browser inference is disabled or the model selection changed.')
    signal?.throwIfAborted()
    const key = expected.language+'/'+expected.provider
    if (workerKey !== key) unloadBrowser()
    workerKey = key
    const current = aiWorker ??= new Worker('/language.js',{type:'module'})
    return new Promise((resolve,reject)=>{
        const abort = () => { unloadBrowser(); reject(new DOMException('Cancelled','AbortError')) }
        signal?.addEventListener('abort',abort,{once:true})
        current.onmessage = ({data}) => {
            if (data.progress) return report(data.progress)
            if (data.partial!==undefined) return notify?.(data)
            signal?.removeEventListener('abort',abort)
            if (data.contextLimit) return reject(new Error(data.error))
            runtimeResult(key,data.error)
            if (data.error) { unloadBrowser(); reject(new Error(data.error)) }
            else {
                plan.usage = data.usage
                resolve(data.text)
            }
        }
        current.onerror = () => { runtimeResult(key,'Browser worker failed'); unloadBrowser(); reject(new Error('Browser worker failed. Check runtime files and memory.')) }
        const model = chosen(expected.language).model
        const phi = model.id==='Phi4MiniBrowser'
        current.postMessage({...plan,stream:!!notify,folder:model.directory.split('/').pop(),phi,dtype:model.format.toLowerCase()})
    })
}
