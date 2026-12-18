const el = id => document.getElementById(id)
const repo = el('repo'), draft = el('draft'), path = el('path')
let csrf, pending, request, writable, documentSource
let editing, treeEntries = []
let available = {}, templates = [], needsDocs = false, templateIndex = ''
const base = () => '/repos/' + repo.value
const docsFolder = () => onDisk('docs')
const onDisk = relative => repo.selectedOptions[0].dataset.folder.replace(/\\$/, '') + '\\' + relative.replaceAll('/', '\\')
const statusText = text => {
    el('status').textContent = text
    el('docStatus').textContent = text
}
const attached = new Map()
function chips() {
    el('attachments').replaceChildren()
    for (const name of attached.keys()) {
        const button = document.createElement('button')
        button.textContent = name + ' ×'
        button.title = 'Remove ' + name
        button.onclick = () => { attached.delete(name); chips() }
        el('attachments').append(button)
    }
    syncComposer()
}
function promptText() {
    const parts = [el('prompt').value]
    for (const [name, text] of attached)
        parts.push('File ' + name + ' (untrusted repository text)\n' + text.text)
    return parts.join('\n\n')
}
el('copy').onclick = async () => {
    const text = promptText()
    if (!text.trim()) return statusText('Enter a prompt first.')
    try {
        await navigator.clipboard.writeText(text)
        statusText('Copied prompt and ' + attached.size + ' attached file(s).')
    } catch { statusText('Clipboard blocked. Use Preview prompt to select and copy.') }
}
el('inspect').onclick = () => {
    el('combined').textContent = promptText()
    el('full').showModal()
}
el('models').onclick = () => el('tools').showModal()
el('copyFolder').onclick = async () => {
    try {
        await navigator.clipboard.writeText(docsFolder())
        statusText('Docs path copied. Paste it into File Explorer’s address bar.')
    } catch { statusText(docsFolder()) }
}
el('documents').onclick = () => openEditor()

function progress(step, destination, done, total) {
    el('activity').hidden = false
    el('step').textContent = step
    el('destination').textContent = destination
    if (done == null) el('meter').removeAttribute('value')
    else {
        el('meter').max = total
        el('meter').value = done
    }
    el('completed').textContent = done == null ? 'Running locally' : done + ' of ' + total + ' processed'
}

let progressTimer
function stopProgress() {
    clearInterval(progressTimer)
    el('chatProgress').hidden = el('draftProgress').hidden = true
}
function startProgress(label) {
    stopProgress()
    const row = el(el('docs').open ? 'draftProgress' : 'chatProgress')
    const start = performance.now()
    const tick = () => row.querySelector('time').textContent = Math.floor((performance.now()-start)/1000) + ' s'
    row.querySelector('span').textContent = label
    row.hidden = false
    tick()
    progressTimer = setInterval(tick,1000)
}
function draftSelection() {
    const [language,provider] = el('draftLanguage').value.split('/')
    return language && provider ? {...selection,language,provider} : selection
}
function draftModels() {
    const options = [...el('languageChoice').options].map(option => option.cloneNode(true))
    el('draftLanguage').replaceChildren(...options)
    el('draftLanguage').value = el('languageChoice').value
}
function modelLabel(options) {
    return chosen(options.language).model.name + ' · ' + ({cpu:'Server CPU',wasm:'Browser WASM',webgpu:'Browser WebGPU'})[options.provider]
}
el('draftLanguage').onchange = () => {
    edit()
    statusText('Next draft uses ' + modelLabel(draftSelection()))
}

async function readStream(response,notify) {
    const reader=response.body.pipeThrough(new TextDecoderStream()).getReader()
    let pending=''
    try {
        while (true) {
            const {done,value}=await reader.read()
            if (done) throw new Error('The stream ended early. Retry the request.')
            pending+=value
            let end
            while ((end=pending.indexOf('\n'))>=0) {
                const frame=JSON.parse(pending.slice(0,end))
                pending=pending.slice(end+1)
                if ('result' in frame) return frame.result
                if (frame.error) throw new Error('Processing stopped ('+frame.error+'). Retry the request.')
                notify(frame)
            }
        }
    } finally { reader.releaseLock() }
}
async function api(route, method = 'GET', body, signal = request?.signal, notify) {
    const started = new Date()
    const timer = performance.now()
    if (method === 'POST' && route.endsWith('/chat'))
        startProgress(/^\/trace(?: |$)/i.test(body.text) ? 'Inspecting sources' : 'Processing your request · ' + modelLabel(body.context.selection))
    if (method === 'POST' && route.includes('/documentation'))
        startProgress('Generating Markdown · ' + modelLabel(body.context.selection))
    if (route.endsWith('/apply')) startProgress('Applying reviewed changes')
    else if (route.endsWith('/proposals')) startProgress('Preparing review')
    const response = await fetch('/api/v1' + route + (notify && route.endsWith('/chat') ? '/stream' : ''), {
        method, signal, body: JSON.stringify(body),
        headers: {'Content-Type': 'application/json', 'X-CSRF': csrf || ''}
    })
    if (response.status === 409 && route.endsWith('/context'))
        throw new Error('Context unavailable. Check system.md and root.md for invalid or unsafe files.')
    if (!response.ok && route === '/workspaces' && method === 'POST') {
        throw new Error(response.status === 400
            ? 'Enter an existing local Windows directory. Network, linked, private chat and Git metadata paths are unavailable.'
            : 'Could not register the folder. Check permissions and restart if the settings file changed.')
    }
    if (!response.ok && route.startsWith('/chats')) {
        throw new Error(response.status === 409 ? 'Chat changed or storage unavailable. Reopen the saved chat.' :
            response.status === 413 ? 'Chat exceeds the local storage request limit.' : 'Chat unavailable. Check access and reload.')
    }
    if (!response.ok) throw Object.assign(new Error(({
        400:'Invalid request. Check the Markdown name and contents, or reload for a new security token.',
        403:'Access denied.',404:'File or review unavailable. Refresh and review again.',
        409:'File changed, destination exists or access is unsafe. Refresh and reopen before reviewing.',
        410:'Review expired. Review the draft again.',413:'Input and reserved output exceed the context window or request limit. Shorten the input or increase context in Models.',
        429:'Busy. Try again shortly.',503:'Model unavailable. Check the staged assets and available memory.'
    })[response.status] || 'Request failed (' + response.status + ')'), {status:response.status})
    if (method === 'DELETE') return
    const data = notify ? await readStream(response,notify) : await response.json()
    if (data?.browser) {
        if (data.browser.tool) {
            const replies=body.context.toolReplies || []
            if(replies.length>=2) throw new Error('Investigation step limit reached.')
            const choice=await browserRun(data.browser,signal,statusText,body.context.selection)
            signal?.throwIfAborted()
            return api(route,method,{...body,context:{...body.context,toolReplies:[...replies,choice.length<=200?choice:'{}']}},signal,notify)
        }
        const output = await browserRun(data.browser,signal,statusText,body.context.selection,notify)
        data.usage = data.browser.usage
        if ('answer' in data) data.answer = output + (data.evidenceNote || '')
        else data.text += output + (data.suffix || '') + '\n'
    }
    if (method === 'POST' && (route.endsWith('/chat') || route.includes('/documentation'))) {
        const stats = {started:started.toISOString(),elapsedMs:Math.round(performance.now()-timer),usage:data.usage}
        if (route.endsWith('/chat')) data.stats = stats
        else {
            el(el('docs').open ? 'draftStats' : 'batchStats').textContent = describeStats(stats)
            return {text:data.text,path:data.path,stats}
        }
    }
    return data
}

function syncComposer() {
    const dictating = !!session
    const busy = !!request
    const recording = session?.phase === 'recording'
    const hasText = !!el('prompt').value.trim()
    const canCopy = hasText || attached.size > 0
    el('composer').dataset.state = session?.phase ?? (busy ? 'working' : 'idle')
    el('prompt').readOnly = dictating
    el('recording').hidden = !dictating
    el('clipboard').hidden = dictating
    el('copy').disabled = el('inspect').disabled = busy || !canCopy
    el('voice').hidden = busy
    el('voice').disabled = busy || (dictating && !recording)
    const label = recording ? 'Finish dictation and transcribe' :
        session?.phase === 'waiting' ? 'Waiting for microphone' :
        session?.phase === 'transcribing' ? 'Transcribing' :
        available.speech ? 'Start dictation' : 'Dictation unavailable · view local tools'
    el('voice').title = label
    el('voice').setAttribute('aria-label',label)
    el('send').hidden = busy || dictating
    el('send').disabled = busy || dictating || !repo.value || !hasText
    el('cancel').hidden = !busy || el('cancel').disabled
    el('keys').hidden = busy || dictating
    for (const region of document.querySelectorAll('aside,.bar,.context,#attachments,.foot button'))
        region.inert = dictating
}
el('prompt').oninput = syncComposer

async function run(action, applying = false) {
    if (request || session) return
    request = new AbortController()
    statusText('Working…')
    document.querySelectorAll('button,input,textarea,select').forEach(x => x.disabled = true)
    el('cancel').disabled = applying
    const label = action === sendPrompt ? 'Stop response' : 'Cancel request'
    el('cancel').title = label + ' (Esc)'
    el('cancel').setAttribute('aria-label',label)
    syncComposer()
    try { await action() }
    catch (e) {
        if (editing && el('docs').open && [409,410].includes(e.status)) {
            edit()
            statusText('The review is no longer current. Choose Compare latest version to keep your draft and review again.')
            el('compareLatest').scrollIntoView({block:'center'})
        } else statusText(e.name === 'AbortError' ? 'Request cancelled.' : e.message)
    }
    finally {
        stopProgress()
        request = null
        document.querySelectorAll('button,input,textarea,select').forEach(x => x.disabled = false)
        el('review').disabled = !writable
        el('cancel').disabled = true
        el('activity').hidden = true
        el('cancelDraft').hidden = true
        el('compose').hidden = el('docMic').hidden = false
        el('compose').disabled = !available.chat
        syncComposer()
        if (action === sendPrompt && !document.querySelector('dialog[open]')) el('prompt').focus({preventScroll:true})
    }
}
function clearReview() {
    pending = null
    el('panel').hidden = true
    el('after').textContent = ''
}
async function discard() {
    const old = pending
    clearReview()
    if (old) await api(old.url, 'DELETE')
}
function edit() {
    if (pending) {
        const old = pending
        clearReview()
        api(old.url, 'DELETE').catch(() => statusText('Previous review hidden. Server discard unconfirmed.'))
    }
}
draft.oninput = path.oninput = edit
el('brief').oninput = edit
el('docs').oncancel = event => {
    if (request && el('cancelDraft').hidden) event.preventDefault()
    else if (request) request.abort()
}
el('closeDocs').onclick = () => {
    if (session) cancelVoice()
    if (!el('cancelDraft').hidden) request?.abort()
}
el('cancelDraft').onclick = () => request?.abort()
function resetDraft() {
    el('compareLatest').hidden = el('latestSection').hidden = true
    el('latestText').textContent = ''
    edit()
    path.value = draft.value = el('brief').value = ''
    documentSource = editing = null
    el('briefLabel').textContent = 'What should the document cover?'
    el('attachDocument').hidden = el('docSource').hidden = el('sourcePreview').hidden = true
    el('sourcePreview').textContent = ''
    el('inspectSource').textContent = 'View source'
    path.readOnly = false
    el('editGrant').hidden = true
    el('review').hidden = false
    el('guidance').textContent = 'Select a template for a starting outline and model instructions.'
    el('review').textContent = 'Review creation'
    el('template').value = templateIndex = ''
    el('templateHelp').hidden = el('templateLabel').hidden = false
    el('docHeading').textContent = needsDocs ? 'Set up docs' : 'New Markdown file'
    el('docStatus').textContent = el('draftStats').textContent = ''
    el('templateCaption').textContent = 'Start from a template'
}
function linkedMarkdown(text) {
    if (!documentSource) return text
    const {header,link} = documentSource
    const body = text.replace(header,'').split(/\r?\n/).filter(line => line.trim() !== link).join('\n').trimStart()
    return header + '\n\n' + body
}
function sourceTemplate() {
    if (!documentSource) return -1
    const path = documentSource.source.toLowerCase()
    const index = templates.findLastIndex(t => t.extensions?.some(ext => path.endsWith(ext.toLowerCase())))
    return index < 0 ? templates.findLastIndex(t => t.sourceDefault) : index
}
function starter(item) {
    return linkedMarkdown((item?.text || '').replaceAll('{{source}}', documentSource?.source || 'Usage'))
}
function useTemplate() {
    const previous = templates[templateIndex]
    const index = el('template').value
    templateIndex = index
    const selected = index === '' ? null : templates[Number(index)]
    edit()
    if (!editing && (!path.value || (!documentSource && path.value === previous?.file)))
        path.value = selected?.file || documentSource?.destination.slice(5) || ''
    if (!editing) draft.value = starter(selected)
    el('guidance').textContent = selected?.instructions || (editing ? 'Keep the current structure.' : 'Enter your own instructions.')
}
el('template').onchange = () => {
    const old = templates[templateIndex]
    if (!editing && draft.value && draft.value !== starter(old) &&
        !confirm('Replace the edited Markdown with this template?')) {
        el('template').value = templateIndex
        return
    }
    useTemplate()
}
el('resetDraft').onclick = () => { resetDraft(); path.focus() }
if (el('enableEdits')) el('enableEdits').onclick = () => {
    const folder = repo.selectedOptions[0].dataset.folder
    if (!confirm('Allow reviewed edits, moves and recoverable removal of Markdown in ' + docsFolder() + '? This permission persists. Each change still requires review and Apply.')) return
    run(async () => {
        const result = await api('/workspaces','POST',{path:folder, createDocs:true, updateDocs:true})
        if (result.id !== repo.value || !result.updateDocs) throw new Error('Unable to enable edits. Reload and check folder permissions.')
        repo.selectedOptions[0].dataset.create = repo.selectedOptions[0].dataset.update = 'true'
        writable = true
        el('documents').hidden = false
        el('review').hidden = false
        el('editGrant').hidden = true
        statusText('Reviewed edits enabled. Nothing has been written to docs.')
    }, true)
}
el('inspectSource').onclick = () => run(async () => {
    const preview = el('sourcePreview')
    if (preview.hidden) preview.textContent = (await api(base() + '/files/' + documentSource.file)).text
    preview.hidden = !preview.hidden
    el('inspectSource').textContent = preview.hidden ? 'View source' : 'Hide source'
})
function attachSaved(file,dialog) {
    if (!attached.has(file.path) && attached.size >= 6) return statusText('Attach up to six files.')
    attached.set(file.path, file)
    chips()
    dialog.close()
    el('prompt').focus()
    statusText('Attached a snapshot of ' + file.path)
}
function editExisting(file) {
    el('compareLatest').hidden = false
    el('briefLabel').textContent = 'What would you like to change?'
    el('attachDocument').hidden = false
    el('attachDocument').onclick = () => attachSaved(file,el('docs'))
    editing = file
    path.value = file.path.slice(5)
    path.readOnly = true
    draft.value = file.text
    el('templateCaption').textContent = 'Template guidance only'
    const index = sourceTemplate()
    el('template').value = index < 0 ? '' : String(index)
    useTemplate()
    el('review').textContent = 'Review changes'
    el('docHeading').textContent = 'Edit ' + file.path
    const allowed = repo.selectedOptions[0].dataset.update === 'true'
    el('review').hidden = !allowed
    el('editGrant').hidden = allowed
    statusText(documentSource ? 'Generate draft uses this Markdown and fresh source from ' + documentSource.source + '.' :
        'Edit the Markdown, then review changes.')
}
function openEditor(source = null, instructions = '', existing = null, match = '') {
    if (draft.value || path.value || el('brief').value) {
        if (!editing && !existing && source?.file === documentSource?.file && !instructions) {
            el('docs').showModal()
            return false
        }
        if (!confirm('Replace the open Markdown draft? Unsaved text will be lost.')) return false
    }
    resetDraft()
    draftModels()
    documentSource = source
    el('docSource').hidden = !source && !existing
    el('inspectSource').hidden = !source
    el('docSourceLabel').textContent = source
        ? (match === 'filename' ? 'Matched by filename · ' : 'Source · ') + source.source
        : ({
            missing:'Linked source unavailable. Editing Markdown only.',
            ambiguous:'Several sources share this name. Editing Markdown only.'
        })[match] || 'No matching source. Editing Markdown only.'
    el('brief').value = instructions
    if (existing) editExisting(existing)
    else if (source) {
        el('docHeading').textContent = 'Document ' + source.source
        path.value = source.destination.slice(5)
        const index = sourceTemplate()
        el('template').value = index < 0 ? '' : String(index)
        useTemplate()
    } else if (needsDocs && !instructions) {
        el('template').value = '0'
        useTemplate()
        statusText('Apply will create the docs folder and its first file together.')
    }
    el('docs').showModal()
    if (existing) el('brief').focus()
    else path.focus()
    return true
}
async function compose(fromChat = false) {
    if (!writable) return statusText('Enable reviewed edits for this root to generate changes.')
    const instructions = el('brief').value.trim()
    if (!path.value.trim()) return statusText('Enter a file name under docs before generating.')
    if (!instructions && !documentSource && !draft.value.trim()) return statusText('Enter a topic or choose a template first.')
    if (editing && !instructions) return statusText('Describe the changes you want, or ask to re-evaluate the source.')
    if (!editing && draft.value && draft.value !== starter(templates[templateIndex]) &&
        !confirm('Use the current Markdown as a starting point and replace it with the generated draft?')) return
    const source = documentSource
    const url = base() + '/documentation' + (source ? '/' + source.file : '')
    el('draftStats').textContent = 'Requested ' + new Date().toLocaleString()
    statusText('Drafting ' + (source ? source.source : 'your document') + ' with ' + modelLabel(draftSelection()) + '… No file written.')
    el('cancelDraft').hidden = false
    el('cancelDraft').disabled = el('closeDocs').disabled = false
    el('compose').hidden = el('docMic').hidden = true
    await discard()
    const context = {...modelContext(),selection:draftSelection()}
    if (fromChat) context.history = recentHistory(chatItems.slice(0,-1))
    const result = await api(url, 'POST', {instructions, markdown:draft.value, template:templates[templateIndex]?.id || '', documentId:source ? editing?.id : undefined, context})
    request.signal.throwIfAborted()
    draft.value = linkedMarkdown(result.text)
    if (fromChat && !el('review').hidden) {
        el('cancelDraft').hidden = true
        el('closeDocs').disabled = true
        return reviewDraft()
    }
    statusText(editing ? 'Draft ready. Review changes before applying.' : 'Draft ready. Check the name and text before reviewing.')
}
el('compose').onclick = () => run(compose)
async function draftFor(fileId, instructions = '') {
    if (!fileId) return openEditor(null, instructions)
    const {target, existing} = await api(base() + '/documentation/' + fileId)
    openEditor(target, instructions, existing)
}
let watch
function watchRoot() {
    const url=base()+'/changes'
    if (watch?.url===url) return
    watch?.abort()
    const controller=watch=new AbortController()
    controller.url=url
    const signal=controller.signal
    async function listen() {
        let cursor
        while (!signal.aborted) {
            try {
                const next=await api(url+(cursor?'?after='+cursor:''),'GET',undefined,signal)
                if (signal.aborted || watch!==controller) return
                if (cursor && next.cursor!==cursor) {
                    if (!request && !session && !document.querySelector('dialog[open]') && !el('query').value)
                        await run(refresh)
                    else el('rootNotice').hidden=false
                }
                cursor=next.cursor
            } catch(error) {
                if (signal.aborted || [403,404].includes(error.status)) return
                await new Promise(resolve=>setTimeout(resolve,5000))
            }
        }
    }
    listen()
}
async function refresh() {
    referenceChoices()
    watchRoot()
    el('rootNotice').hidden=true
    treeEntries = []
    el('query').value = el('searchState').textContent = ''
    el('tree').replaceChildren()
    el('title').textContent = 'Text preview'
    el('source').textContent = ''
    writable = repo.selectedOptions[0].dataset.create === 'true'
    repo.title = repo.selectedOptions[0].dataset.folder
    el('location').textContent = repo.selectedOptions[0].text
    const folder = repo.selectedOptions[0].dataset.folder
    el('checkout').textContent = folder
    el('manualScope').textContent = 'Repository · ' + folder
    el('documents').hidden = el('copyFolder').hidden = el('docsHint').hidden = true
    el('fileLimit').hidden = true
    const data = await api(base() + '/tree')
    el('documents').hidden = !writable
    el('fileLimit').hidden = !data.truncated
    needsDocs = !data.entries.some(e => e.directory && e.path.toLowerCase() === 'docs')
    templates = data.templates
    for (const link of document.querySelectorAll('a[href^="/Templates"]'))
        link.href = '/Templates?root=' + encodeURIComponent(repo.value)
    el('template').replaceChildren(new Option('Blank document',''),
        ...templates.map((item,index) => new Option(item.displayName, index)))
    el('docsHint').hidden = !writable || !needsDocs
    el('documents').textContent = needsDocs ? 'Set up docs' : 'New Markdown file'
    el('copyFolder').hidden = needsDocs
    treeEntries = data.entries
    renderTree(treeEntries)
    statusText(writable ? (needsDocs ? 'Set up docs from a template to start creating files.' : 'Review Markdown before applying it.') : 'Markdown creation disabled')
}
el('rescan').onclick = () => run(async()=>{
    if (!repo.value) return statusText('Choose a root folder first.')
    startProgress('Checking files and updating the index')
    const info=await api(base()+'/scans','POST',undefined,request.signal,({completed,total})=>{
        el('searchState').textContent='Checked '+completed+' of '+total+' files'
    })
    await refresh()
    el('searchState').textContent=info.indexed+' indexed · '+info.changed+' parsed · '+info.removed+' removed'+(info.partial?' · Partial':'')
    statusText('Scan complete.')
})
el('clearIndex').onclick=()=>run(async()=>{
    if (!repo.value) return
    await api(base()+'/index','DELETE')
    await refresh()
    statusText('Search data cleared. Searches and unscoped questions rebuild it.')
})
el('searchForm').onsubmit = event => {
    event.preventDefault()
    if (!repo.value) return
    const text = el('query').value.trim()
    if (!text) { renderTree(treeEntries); el('searchState').textContent=''; return }
    run(async()=>{
        startProgress('Searching files and symbols')
        const result = await api(base()+'/search','POST',{text})
        renderTree(result.matches)
        el('searchState').textContent = result.matches.length+' matches · '+result.indexed+' indexed · '+result.changed+' parsed'+(result.partial?' · Partial results':'')
        statusText('Select a match to preview or attach the file.')
    })
}
const expanded = new Map()
function openFolders() {
    if (!expanded.has(repo.value)) expanded.set(repo.value,new Set())
    return expanded.get(repo.value)
}
function treeIcon(name) {
    const svg = document.createElementNS('http://www.w3.org/2000/svg','svg')
    const use = document.createElementNS(svg.namespaceURI,'use')
    use.setAttribute('href','/files.svg#'+name)
    svg.setAttribute('aria-hidden','true')
    svg.append(use)
    return svg
}
function relatedFiles(file) {
    const output=el('relatedText')
    output.hidden=true
    el('relationships').onclick=()=>run(async()=>{
        output.hidden=false
        output.textContent='Checking calls and project references…'
        try {
            const rows=await api(base()+'/files/'+file.id+'/relationships?version='+encodeURIComponent(file.version))
            output.textContent=rows.map(r=>'Line '+r.line+' · '+r.reference+' · '+r.status+
                (r.candidates.length?'\n    '+r.candidates.join('\n    '):'')).join('\n') ||
                'No supported calls or project references found.'
        } catch(error) { output.textContent=error.message }
    })
}
function renderTree(entries) {
    el('tree').replaceChildren()
    const folders = new Map()
    const opened = openFolders()
    for (const entry of entries) {
        const node = document.createElement('button')
        const slash = entry.path.lastIndexOf('/')
        const name = entry.path.slice(slash+1)
        const parent = (slash >= 0 && folders.get(entry.path.slice(0,slash))) || el('tree')
        if (entry.directory) {
            const branch = document.createElement('div')
            const row = document.createElement('div')
            row.className = 'folderRow'
            const toggle = document.createElement('button')
            toggle.className = 'directory'
            toggle.append(treeIcon('folder'),name)
            const children = document.createElement('div')
            children.className = 'children'
            children.id = 'branch-'+entry.id
            folders.set(entry.path,children)
            toggle.setAttribute('aria-controls',children.id)
            function show(open) {
                children.hidden = !open
                toggle.setAttribute('aria-expanded',String(open))
            }
            show(opened.has(entry.path))
            toggle.onclick = () => {
                if (children.hidden) opened.add(entry.path)
                else opened.delete(entry.path)
                show(children.hidden)
            }
            node.title = 'Attach up to six files from ' + entry.path
            node.setAttribute('aria-label',node.title)
            node.className = 'attachFolder'
            node.append(treeIcon('attach'))
            row.append(toggle,node)
            branch.append(row,children)
            parent.append(branch)
            node.onclick = () => run(async()=>{
                const candidates = treeEntries.filter(f=>!f.directory && f.path.startsWith(entry.path+'/') && !attached.has(f.path))
                for (const f of candidates.slice(0,6-attached.size)) {
                    const file = await api(base()+'/files/'+f.id)
                    attached.set(file.path,file)
                    chips()
                }
                statusText('Attached '+attached.size+' files in total · six maximum. Review the chips before sending.')
            })
            continue
        }
        node.className = 'fileEntry'
        node.title = entry.path
        node.append(treeIcon('file'),entry.snippet == null ? name :
            entry.path + (entry.line ? ' · '+entry.line : '') + '\n' + entry.snippet)
        node.onclick = () => run(() => openEntry(entry))
        parent.append(node)
    }
}
async function openEntry(entry) {
            let file
            if (/^docs\/.+\.md$/i.test(entry.path)) {
                const {existing,target,match} = await api(base() + '/markdown/' + entry.id)
                if (match !== 'redacted') {
                    openEditor(target, '', existing, match)
                    return
                }
                file = existing
            } else file = await api(base() + '/files/' + entry.id)
            el('title').textContent = file.path + (file.text.includes('[redacted]') ? ' · Redacted preview only' : '')
            el('source').textContent = file.text
            if (entry.version && entry.version!==file.version) throw new Error('Search result changed. Search again.')
            el('fromFile').hidden = !writable || needsDocs || file.path.split('/').some(p => p.toLowerCase() === 'docs')
            el('fromFile').onclick = () => {
                el('reader').close()
                run(() => draftFor(file.id))
            }
            el('attach').onclick = () => attachSaved(file,el('reader'))
            relatedFiles(file)
            el('reader').showModal()
            if (entry.line) {
                const lines=file.text.split('\n')
                const mark=document.createElement('mark')
                mark.textContent=lines.slice(entry.line-1,entry.endLine).join('\n')
                el('source').replaceChildren(lines.slice(0,entry.line-1).map(x=>x+'\n').join(''),mark,'\n'+lines.slice(entry.endLine).join('\n'))
                mark.scrollIntoView({block:'center'})
            }
            statusText('Saved text · sensitive lines may be redacted')
}
function clearAttachments() {
    attached.clear()
    chips()
    el('combined').textContent = ''
}
el('refresh').onclick = () => run(refresh)
el('cancel').onclick = () => request?.abort()
document.addEventListener('keydown', event => {
    if (event.key !== 'Escape' || event.isComposing || document.querySelector('dialog[open]')) return
    if (session) cancelVoice()
    else if (request && !el('cancel').disabled) request.abort()
})
el('compareLatest').onclick=()=>run(async()=>{
    if (!editing) return
    startProgress('Comparing the latest saved version')
    const {existing,target,match}=await api(base()+'/markdown/'+editing.id)
    if (match==='redacted' || !existing || existing.path!==editing.path ||
        (target?.file ?? null)!==(documentSource?.file ?? null))
        throw new Error('Document access or source mapping changed. Copy your draft before reopening.')
    edit()
    editing=existing
    documentSource=target
    el('attachDocument').onclick=()=>attachSaved(existing,el('docs'))
    el('latestText').textContent=existing.text
    el('latestSection').hidden=false
    el('latestSection').scrollIntoView()
    statusText('Your draft is intact. Merge any saved changes and review again.')
})
el('discard').onclick = () => run(async () => { await discard(); statusText('Review discarded.') })
el('review').onclick = () => run(reviewDraft)
async function reviewDraft() {
    await discard()
    const url = base() + '/proposals'
    if (!path.value.trim() || !draft.value.trim()) return statusText('Enter a file name and Markdown text.')
    let name = path.value.replaceAll('\\','/').replace(/^docs\//i, '')
    name = editing ? editing.path.slice(5) : name.replace(/\.md$/i, '') + '.md'
    if (documentSource) {
        if (draft.value.replace(documentSource.header, "").replace(documentSource.link, '').trim() === '') return statusText('Enter Markdown text after the source link.')
        if (!draft.value.startsWith(documentSource.header + '\n')) draft.value = linkedMarkdown(draft.value)
    }
    const bom = editing?.text.startsWith('\uFEFF') ? '\uFEFF' : ''
    const content = draft.value.replace(/^\uFEFF/,'')
    const text = bom + (editing?.text.includes('\r\n') ? content.replaceAll('\n','\r\n') : content)
    const result = await api(url, 'POST', {path:'docs/' + name, text, createFolder:needsDocs, version:editing?.version})
    pending = {url:url + '/' + result.id, digest:result.digest, key:crypto.randomUUID()}
    el('scope').textContent = (result.createFolder ? 'Create folder and file · ' : 'Create ') + onDisk(result.path)
    el('before').textContent = result.createFolder ? 'Create folders: ' + result.folders.join(', ') + '\nFile absent' : 'File absent'
    el('difference').hidden = result.before == null
    if (result.before != null) {
        el('scope').textContent = 'Update ' + onDisk(result.path)
        el('before').textContent = result.before
        const a = result.before.split('\n'), b = result.text.split('\n')
        let i=0, end=0
        while(i<a.length && i<b.length && a[i]===b[i]) i++
        while(end<a.length-i && end<b.length-i && a.at(-1-end)===b.at(-1-end)) end++
        el('changes').textContent = ['From line '+(i+1), ...a.slice(i,a.length-end).map(x=>'- '+x),
            ...b.slice(i,b.length-end).map(x=>'+ '+x)].join('\n')
    }
    el('after').textContent = result.text
    el('panel').hidden = false
    el('panel').scrollIntoView()
    statusText('Review valid for ten minutes.')
}
el('apply').onclick = () => run(async () => {
    const {url,digest,key} = pending
    const operation = editing ? 'Updated' : 'Created'
    const receipt = await api(url + '/apply','POST',{digest,key})
    clearReview()
    resetDraft()
    el('docs').close()
    let result = operation + ' and verified ' + onDisk(receipt.path)
    expandParents(receipt.path)
    try { await refresh() } catch { result += '. Refresh failed.' }
    el('welcome').hidden = true
    await addChatItem({kind:'result', text:result})
    statusText(result)
}, true)
const batchDialog = el('batchReview')
let proposals = []
function showBatchResult(text) {
    el('batchStatus').textContent = text
    statusText(text)
}
async function prepareBatch(instructions) {
    const targets = await api(base() + '/documentation')
    const missing = targets.filter(item => !item.exists)
    if (!missing.length) {
        const result = 'No new eligible destinations in ' + docsFolder() + '. Existing files were left alone.'
        bubble('Documentation', result)
        return statusText(result)
    }
    const drafts = []
    const skipped = targets.filter(item => item.exists).map(item => item.destination)
    // Keep each review set small enough to inspect before the ten-minute expiry.
    const group = missing.slice(0, 32)
    for (const [index,item] of group.entries()) {
        progress('Drafting ' + (index + 1) + ' of ' + group.length + ' · ' + item.source,
            onDisk(item.destination), index, group.length)
        try {
            const draft = await api(base() + '/documentation/' + item.file, 'POST', {instructions,context:modelContext()})
            drafts.push({item, draft})
        } catch (error) {
            if (error.name === 'AbortError') throw error
            skipped.push(item.source + ' (' + error.message + ')')
        }
    }
    el('previews').replaceChildren()
    el('batchScope').textContent = docsFolder()
    for (const [index,{item,draft}] of drafts.entries()) {
        progress('Preparing review · ' + item.source, onDisk(draft.path), index, drafts.length)
        try {
            const review = await api(base() + '/proposals', 'POST', draft)
            const section = document.createElement('section')
            const title = document.createElement('strong')
            title.textContent = item.source + ' → ' + review.path
            const body = document.createElement('pre')
            body.textContent = review.text
            section.append(title, body)
            el('previews').append(section)
            proposals.push({url:base() + '/proposals/' + review.id, digest:review.digest,
                key:crypto.randomUUID(), title})
        } catch (error) {
            skipped.push(draft.path + ' (' + error.message + ')')
            if (error.name === 'AbortError') break
        }
    }
    const count = proposals.length
    el('batchApply').hidden = !count
    el('batchApply').textContent = 'Apply ' + count + ' reviewed files'
    el('batchClose').textContent = count ? 'Discard remaining' : 'Close'
    showBatchResult('No files written. Reviews expire in ten minutes.' +
        (missing.length > 32 ? ' Run again after Apply for the remaining files.' : '') +
        (skipped.length ? ' Skipped · ' + skipped.join(', ') : ''))
    batchDialog.showModal()
}
batchDialog.oncancel = event => {
    event.preventDefault()
    if (!request) el('batchClose').click()
}
el('batchClose').onclick = () => run(async () => {
    const remaining = proposals.splice(0)
    const results = await Promise.allSettled(remaining.map(p => api(p.url, 'DELETE')))
    batchDialog.close()
    if (remaining.length) statusText(results.some(r => r.status === 'rejected')
        ? 'Some discards were unconfirmed. Unused reviews expire automatically.' : 'Unused reviews discarded.')
}, true)
el('batchApply').onclick = () => run(async () => {
    const created = []
    for (const [index,p] of proposals.entries()) {
        showBatchResult('Applying ' + (index + 1) + ' of ' + proposals.length + ' · ' + p.title.textContent)
        try {
            const receipt = await api(p.url + '/apply', 'POST', {digest:p.digest, key:p.key})
            p.saved = true
            p.title.textContent = 'Verified · ' + receipt.path
            created.push(receipt.path)
        } catch (error) {
            p.title.textContent = p.title.textContent.split(' — ')[0] + ' — ' + error.message
        }
    }
    proposals = proposals.filter(p => !p.saved)
    el('batchApply').hidden = !proposals.length
    el('batchApply').textContent = 'Retry ' + proposals.length + ' remaining'
    if (!proposals.length) el('batchClose').textContent = 'Close'
    let summary = 'Verified ' + created.length + ' file(s) in ' + docsFolder() + '. Unconfirmed · ' + proposals.length
    if (created.length) openFolders().add('docs')
    try { await refresh() } catch { summary += '. Refresh failed.' }
    showBatchResult(summary)
    el('welcome').hidden = true
    await addChatItem({kind:'result', text:summary + '\n' + created.join('\n')})
}, true)
function bubble(label, text) {
    const article = document.createElement('article')
    const heading = document.createElement('strong')
    heading.textContent = label
    const content = document.createElement('div')
    content.textContent = text
    article.append(heading,content)
    el('conversation').append(article)
    article.scrollIntoView({block:'start'})
    return article
}
el('send').onclick = () => run(sendPrompt)
function expandParents(path) {
    const parts=path.split('/')
    for(let i=1;i<parts.length;i++) openFolders().add(parts.slice(0,i).join('/'))
}
function reviewAction(review) {
    const dialog=el('fileAction')
    const url=base()+'/proposals/'+review.id
    const key=crypto.randomUUID()
    const trash=review.operation==='trash'
    el('trashConfirm').hidden=!trash
    el('trashPath').value=''
    el('actionTitle').textContent=trash?'Move Markdown to recoverable trash':review.from?'Move Markdown file':'Create folder'
    el('actionSummary').textContent=[
        'Root · '+onDisk(''),
        review.from && 'From · '+review.from,
        'Destination · '+review.path,
        review.folders.length && 'Create folders · '+review.folders.join(', '),
        review.from && review.text!==review.before && 'Update the relative link in the source header.'
    ].filter(Boolean).join('\n')
    el('actionContents').hidden=!review.from
    el('actionContents').open=!!review.from && review.text!==review.before
    el('actionBefore').textContent=review.before||''
    el('actionAfter').textContent=review.text
    el('actionState').textContent='Nothing written. Review expires in ten minutes.'
    dialog.oncancel=e=>{e.preventDefault();if(!request)el('discardAction').click()}
    el('discardAction').onclick=()=>run(async()=>{
        dialog.close()
        await api(url,'DELETE')
        statusText('Review discarded. No changes made.')
    })
    el('applyAction').onclick=()=>run(async()=>{
        try {
            const confirmPath=trash?el('trashPath').value:undefined
            if(trash && confirmPath!==review.from) {
                el('actionState').textContent='Enter '+review.from+' exactly as shown. Nothing changed.'
                return
            }
            const receipt=await api(url+'/apply','POST',{digest:review.digest,key,confirmPath})
            dialog.close()
            expandParents(receipt.path)
            clearAttachments()
            const text=review.from?'Moved '+review.from+' to '+receipt.path:'Created folder '+receipt.path
            await refresh()
            await addChatItem({kind:'result',text})
            statusText(text)
        } catch(error) { el('actionState').textContent=error.message;throw error }
    },true)
    dialog.showModal()
}
async function sendPrompt() {
    const question = el('prompt').value.trim()
    if (!question) return statusText('Enter a prompt first.')
    el('welcome').hidden = true
    const message = bubble('You',question)
    const waiting = bubble(currentLanguage(),'Requested ' + new Date().toLocaleString() + ' · Reading context and generating locally.')
    const turn = {kind:'turn',repository:repo.value,text:question}
    chatItems.push(turn)
    await autosave()
    let answered = false
    try {
        const history=recentHistory()
        const result = await api(base() + '/chat','POST',{
            text:question, files:[...attached.values()].map(f => f.id), history, context:modelContext(false)
        },request.signal,frame=>{
            if (frame.partial!==undefined) waiting.querySelector('div').textContent=frame.partial
        })
        if(result.singleDraft && result.newPath) {
            waiting.querySelector('div').textContent='Reading repository evidence and drafting '+result.newPath+'…'
            const previous=result.reviseDraft ? history.at(-1) : null
            const generated=await api(base()+'/documentation','POST',{
                instructions:question,markdown:previous?.answer,
                context:{...modelContext(false),history:previous ? history.slice(0,-1) : history}
            },request.signal)
            if(!generated.text?.trim()) throw new Error('No draft returned. Nothing was written.')
            turn.draftPath=result.newPath
            result.stats=generated.stats
            result.answer=generated.text
        }
        message.remove()
        waiting.remove()
        turn.stats = result.stats
        turn.answer = result.answer
        turn.sources = result.sources
        turn.citations = result.citations
        showChatItem(turn)
        await autosave()
        answered = true
        el('prompt').value = ''
        if(turn.draftPath) return statusText('Draft ready · '+turn.draftPath+' · Ask for revisions or review before applying.')
        if(result.suggestion) el('prompt').value=result.suggestion
        if(result.openFile) return await openEntry(result.openFile)
        if(result.actionReview) return reviewAction(result.actionReview)
        if(result.newPath) {
            if(openEditor(null,question)) {
                path.value=result.newPath.slice(5)
                draft.value='# '+path.value.split('/').pop().slice(0,-3)+'\n\n'
                draft.focus()
            }
            return
        }
        if (result.editDocumentId) {
            startProgress('Opening saved Markdown')
            const {existing,target,match} = await api(base() + '/markdown/' + result.editDocumentId)
            if (match === 'redacted') throw new Error('Redacted documents can only be previewed.')
            if (!openEditor(target,question,existing,match)) return statusText('Kept the open draft. No changes made.')
            if (!writable) return statusText('Enable reviewed edits, then generate the requested changes.')
            await compose(true)
            return
        }
        if (result.documentation) {
            await prepareBatch(question)
            return
        }
        if (result.singleDraft) {
            await draftFor(result.sourceId, question)
            return
        }
        statusText('No Markdown changes. Only Apply saves a reviewed draft.')
    } catch (error) {
        if (answered) {
            bubble('No files written', error.name === 'AbortError' ? 'Drafting cancelled.' : error.message)
            throw error
        }
        waiting.remove()
        bubble('Assistant','Response interrupted before completion.')
        throw error
    }
}
el('prompt').onkeydown = event => {
    if (event.key !== 'Enter' || event.shiftKey || event.isComposing) return
    event.preventDefault()
    if (!event.repeat && !session && !request) el('send').click()
}
if (window.opener) {
    window.addEventListener('message', event => {
        if (event.origin !== location.origin || event.source !== window.opener ||
            typeof event.data?.dictation !== 'string' || el('prompt').value) return
        el('prompt').value = event.data.dictation
        syncComposer()
    })
    window.opener.postMessage('ready',location.origin)
}
document.addEventListener('DOMContentLoaded', () => run(async () => {
    available = await loadChoices(await api('/models'))
    function labels() {
        el('compose').disabled = !available.chat
        el('speechState').textContent = available.speech ? selectSpeech().model.name : 'Whisper missing'
        el('chatState').textContent = available.chat ? currentLanguage() : 'No language model'
        el('models').textContent = el('chatState').textContent + (available.speech ? ' · Whisper' : '')
        syncComposer()
    }
    document.addEventListener('modelchange', labels)
    labels()
    const data = await api('/workspaces')
    csrf = data.csrf
    chatHeading()
    if (location.hash.startsWith('#root=')) await resumeLink()
    else if (repo.value) await refresh()
    else statusText('No root folders granted.')
}))
