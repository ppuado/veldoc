const el = id => document.getElementById(id)
let request, available = {}
const statusText = message => el('status').textContent = message
function syncComposer() {
    const active = !!session
    el('recording').hidden = !active
    el('composer').dataset.state = session?.phase ?? 'idle'
    el('voice').disabled = active && session.phase !== 'recording'
    el('voice').textContent = active ? 'Finish' : 'Record'
    el('prompt').readOnly = active
    for (const id of ['speechChoice','microphones']) el(id).disabled = active
    for (const id of ['copy','erase','insert']) el(id).disabled = active || !el('prompt').value
}
el('prompt').oninput = syncComposer
el('erase').onclick = () => { el('prompt').value = ''; syncComposer(); statusText('Cleared.') }
el('copy').onclick = async () => {
    try { await navigator.clipboard.writeText(el('prompt').value); statusText('Copied to clipboard.') }
    catch { el('prompt').select(); statusText('Press Ctrl+C to copy the selected text.') }
}
el('insert').onclick = () => {
    const chat = window.open('/', '_blank')
    if (!chat) return statusText('Allow the chat tab to open or copy the text.')
    function receive(event) {
        if (event.origin !== location.origin || event.source !== chat || event.data !== 'ready') return
        chat.postMessage({dictation:el('prompt').value},location.origin)
        window.removeEventListener('message',receive)
    }
    window.addEventListener('message',receive)
    setTimeout(() => window.removeEventListener('message',receive),30000)
}
document.addEventListener('keydown',event => { if (event.key === 'Escape' && session) cancelVoice() })
document.addEventListener('DOMContentLoaded',async () => {
    try {
        available = await loadChoices(await modelApi('/models'))
        syncComposer()
        statusText(available.speech ? 'Ready for dictation.' : 'Install a Whisper model first.')
    } catch (e) { statusText(e.message) }
})
