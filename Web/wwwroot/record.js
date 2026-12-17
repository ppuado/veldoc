// Capture PCM locally. Only an explicit Send can submit the resulting prompt.
let session
const mic = el('voice'), stopVoice = el('stopVoice')
const recordingLimit = 60
async function microphones() {
    const selector = el('microphones'), previous = selector.value
    try {
        const inputs = (await navigator.mediaDevices.enumerateDevices()).filter(d=>d.kind==='audioinput')
        selector.replaceChildren(new Option(inputs.length ? 'Default microphone' : 'No microphone detected',''))
        for (const [i,m] of inputs.entries()) if (m.deviceId && m.deviceId !== 'default')
            selector.add(new Option(m.label || 'Microphone ' + (i+1),m.deviceId))
        if ([...selector.options].some(o=>o.value===previous)) selector.value=previous
    } catch { selector.replaceChildren(new Option('Microphone unavailable','')) }
}
microphones()
navigator.mediaDevices?.addEventListener('devicechange',microphones)
function syncVoice() {
    syncComposer()
    for (const id of ['speechChoice','microphones','languageChoice']) if (el(id)) el(id).disabled = !!session || !!request
    if (el('docMic')) {
        const inDoc = session?.target === el('brief')
        el('docComposer').dataset.state = inDoc ? session.phase : 'idle'
        el('docPhase').textContent = inDoc ? el('voicePhase').textContent : ''
        const label = inDoc ? (session.phase === 'recording' ? 'Finish dictation' : el('voicePhase').textContent) : 'Dictate instructions'
        el('docMic').title = label
        el('docMic').setAttribute('aria-label',label)
        el('docMic').disabled = inDoc && session.phase !== 'recording'
        el('docCancel').hidden = !inDoc
        for (const x of el('docs').querySelectorAll('button:not(#docMic):not(#docCancel):not(#closeDocs),input,textarea,select'))
            x.disabled = inDoc || !!request
        el('compose').hidden = inDoc
        el('compose').disabled = inDoc || !!request || !available.chat
    }
}
function showPhase(phase, text) {
    session.phase = phase
    el('voicePhase').textContent = text
    syncVoice()
}

// Sample recent PCM peaks for a short, rolling level display. Never upload audio.
function startMeter(current) {
    const canvas = el('wave')
    const ctx = canvas.getContext('2d')
    const levels = new Float32Array(80)
    const started = performance.now()
    ctx.strokeStyle = getComputedStyle(canvas).color
    ctx.lineWidth = 3
    ctx.lineCap = 'round'
    function paint() {
        const seconds = Math.min(recordingLimit, Math.floor((performance.now() - started) / 1000))
        el('elapsed').textContent = Math.floor(seconds / 60) + ':' + String(seconds % 60).padStart(2,'0')
        levels.copyWithin(0,1)
        levels[levels.length - 1] = Math.min(14, Math.sqrt(current.peak) * 20)
        current.peak = 0
        ctx.clearRect(0,0,canvas.width,canvas.height)
        ctx.beginPath()
        levels.forEach((level,i) => {
            ctx.moveTo(i * 6 + 3,15.8 - level)
            ctx.lineTo(i * 6 + 3,16.2 + level)
        })
        ctx.stroke()
    }
    paint()
    current.meter = setInterval(paint,80)
}
function releaseAudio() {
    if (!session) return
    clearInterval(session.meter)
    clearTimeout(session.timeout)
    if (session.processor) session.processor.port.onmessage = null
    session.input?.disconnect()
    session.processor?.disconnect()
    session.stream?.getTracks().forEach(track => track.stop())
    if (session.context?.state !== 'closed') session.context?.close()
    session.context = null
}
function resetVoice() {
    const target = session?.target
    releaseAudio()
    session = null
    syncVoice()
    target?.focus({preventScroll:true})
}
function cancelVoice() {
    speechWorker?.terminate()
    speechWorker = null
    if (!session) return
    resetVoice()
    statusText('Dictation cancelled.')
}
stopVoice.onclick = cancelVoice
window.addEventListener('pagehide', cancelVoice)
mic.onclick = () => startVoice(el('prompt'))
if (el('docMic')) {
    for (const [target,original] of [['docMic','voice'],['docCancel','stopVoice'],['compose','send'],['cancelDraft','cancel']]) {
        for (const icon of el(original).children) el(target).append(icon.cloneNode(true))
    }
    el('docMic').onclick = () => startVoice(el('brief'))
    el('docCancel').onclick = cancelVoice
    el('docs').addEventListener('cancel',e=>{if (session) {e.preventDefault();cancelVoice()}})
}
async function startVoice(prompt) {
    if (!available.speech) return el('tools').showModal()
    if (session?.phase === 'recording') return finishVoice()
    if (session || request) return
    const current = session = {target:prompt,chunks:[],peak:0,start:prompt.selectionStart,end:prompt.selectionEnd}
    showPhase('waiting','Requesting microphone…')
    try {
        statusText('Waiting for microphone access…')
        const context = current.context = new AudioContext({sampleRate:16000})
        await context.resume()
        await context.audioWorklet.addModule('/capture.js')
        if (session !== current) return
        const stream = await navigator.mediaDevices.getUserMedia({audio:el('microphones').value ? {deviceId:{exact:el('microphones').value}} : true})
        if (session !== current) { stream.getTracks().forEach(t => t.stop()); return }
        current.stream = stream
        microphones()
        current.input = context.createMediaStreamSource(stream)
        current.processor = new AudioWorkletNode(context, 'capture')
        current.processor.port.onmessage = e => {
            current.chunks.push(e.data)
            for (const sample of e.data) current.peak = Math.max(current.peak, Math.abs(sample))
        }
        current.input.connect(current.processor)
        current.processor.connect(context.destination)
        showPhase('recording','Recording')
        startMeter(current)
        statusText('Checkmark to transcribe · Esc to discard · 60 second limit')
        current.timeout = setTimeout(finishVoice, recordingLimit * 1000)
        for (const track of stream.getAudioTracks()) {
            track.onended = () => {
                if (session !== current || current.phase !== 'recording') return
                resetVoice()
                statusText('Microphone disconnected. Your original prompt is unchanged.')
                window.dispatchEvent(new Event('microphoneUnavailable'))
            }
        }
    } catch {
        if (session === current) {
            resetVoice()
            statusText('Microphone unavailable. Check site permissions or type your prompt.')
            window.dispatchEvent(new Event('microphoneUnavailable'))
        }
    }
}
function finishVoice() {
    const current = session
    if (current?.phase !== 'recording') return
    showPhase('transcribing','Transcribing…')
    releaseAudio()
    current.processor = null
    const pcm = new Float32Array(current.chunks.reduce((sum, chunk) => sum + chunk.length, 0))
    let offset = 0
    for (const chunk of current.chunks) { pcm.set(chunk,offset); offset += chunk.length }
    current.chunks = []
    if (!pcm.length) { resetVoice(); return statusText('No audio captured. Try again.') }
    statusText('Whisper · processing in this browser')
    const fail = () => {
        if (session !== current) return
        runtimeResult(selection.speech+'/wasm','Speech recognition failed. Verify files and device memory.')
        cancelVoice()
        statusText('Whisper failed. Check the staged speech assets and reload.')
    }
    try {
        speechWorker ??= new Worker('/transcribe.js',{type:'module'})
        speechWorker.onerror = fail
        speechWorker.onmessage = ({data}) => {
            if (data.error) return fail()
            if (session !== current) return
            if (data.progress) return showPhase('transcribing',data.progress)
            runtimeResult(selection.speech+'/wasm',null)
            const prompt = current.target
            if (data.text) {
                const before = prompt.value.slice(0,current.start)
                const after = prompt.value.slice(current.end)
                const left = /\S$/.test(before) ? ' ' : ''
                const right = /^[\p{L}\p{N}]/u.test(after) ? ' ' : ''
                prompt.setRangeText(left + data.text + right,current.start,current.end,'end')
                prompt.dispatchEvent(new Event('input'))
            }
            resetVoice()
            statusText(!data.text ? 'No speech recognized.' : prompt === el('brief')
                ? 'Review your instructions, then choose Generate draft.' : 'Review the transcript, then Copy or Send.')
        }
        speechWorker.postMessage({pcm,model:speechName()},[pcm.buffer])
    } catch { fail() }
}
