// Remember only an opaque ID in this tab, and only when the current account still has access.
try {
    const last = sessionStorage.getItem('selectedRoot')
    if (Array.from(repo.options).some(option => option.value === last)) repo.value = last
} catch { /* Tab storage may be disabled. */ }

// Conversation storage follows the first submitted prompt. File context follows the selector.
let chatItems = [], savedChat = null, dirty = false, activeRoot = repo.value
const rootLabel = id => Array.from(repo.options).find(o => o.value === id)?.dataset.folder || 'Unavailable folder'
const chatFolder = (id, legacy = savedChat?.legacy) => rootLabel(id).replace(/\\$/, '') + (legacy ? '\\chats' : '\\.codeassistant\\context\\chats')

function referenceChoices() {
    const box=el('references')
    if (box.dataset.target===repo.value && box.dataset.count===String(repo.options.length)) return
    box.dataset.target=repo.value
    box.dataset.count=repo.options.length
    box.replaceChildren()
    for(const option of repo.options) {
        if (!option.value || option.value===repo.value) continue
        const label=document.createElement('label'), input=document.createElement('input')
        input.type='checkbox'
        input.value=option.value
        input.autocomplete='off'
        input.onchange=()=>{
            if(box.querySelectorAll(':checked').length>5) {input.checked=false;return statusText('Choose up to five references.')}
            if(input.checked) el('investigate').checked=true
        }
        label.title=option.dataset.folder
        label.append(input,' '+option.dataset.name)
        box.append(label,document.createElement('br'))
    }
}
function modelContext(includeHistory = true) {
    const previous = chatItems.findLast(item => item.repository !== repo.value)
    const investigate=el('investigate').checked
    const references=investigate ? Array.from(el('references').querySelectorAll(':checked'),i=>i.value) : []
    return {instructions:el('instructions').value,previousRoot:previous?.repository,selection,
        investigate,references,
        history:includeHistory ? recentHistory() : undefined}
}
function recentHistory(items = chatItems) {
    return items.filter(item => item.kind === 'turn' && item.answer && item.repository === repo.value)
        .slice(-4).map(item => ({
            question:item.text,answer:item.answer,repository:item.repository,draftPath:item.draftPath
        }))
}
function chatHeading(note, failed = false) {
    const title = savedChat?.title || 'New chat'
    el('chatName').textContent = el('chatName').title = title
    el('renameChat').hidden = !savedChat
    const label = el('chatStateLabel')
    const home = savedChat?.home || repo.value
    label.classList.toggle('error',failed || (!note && dirty))
    if (!note && dirty) note = 'Unsaved changes · ' + chatFolder(home)
    label.textContent = label.title = note || (home ?
        (savedChat ? 'Saved · ' : 'Autosaves to ') + chatFolder(home) : 'Select a root folder')
    el('contextLabel').textContent = el('instructions').value.trim()
        ? 'Chat instructions · active' : 'Chat instructions'
}
el('instructions').oninput = () => { dirty = true; chatHeading('Instructions apply on your next message') }

// Writes are awaited inside the UI request lock. Stopping inference must not abort a save.
async function autosave() {
    if (!chatItems.some(item => item.kind === 'turn')) return
    dirty = true
    chatHeading('Saving…')
    try {
        savedChat = await api(savedChat ? '/chats/' + savedChat.id : '/chats',savedChat ? 'PUT' : 'POST',{
            title:savedChat?.title || '',items:chatItems,
            instructions:el('instructions').value,revision:savedChat?.revision || 0
        },null)
        dirty = false
        chatHeading()
    } catch (error) {
        chatHeading('Not saved · ' + error.message,true)
    }
}

function showChatItem(item) {
    el('welcome').hidden = true
    const folder = rootLabel(item.repository)
    if (item.kind === 'folder') {
        bubble('Root folder',folder).classList.add('change')
    } else if (item.kind === 'turn') {
        const question = bubble('You · ' + folder,item.text)
        const reuse = document.createElement('button')
        reuse.textContent = 'Reuse prompt'
        reuse.onclick = () => {
            if (el('prompt').value && !confirm('Replace your unsent prompt?')) return
            el('prompt').value = item.text
            syncComposer()
            el('prompt').focus()
        }
        question.append(reuse)
        const answer = bubble('Assistant',item.answer || 'Response interrupted before completion.')
        if(item.draftPath) {
            const review=document.createElement('button')
            review.textContent='Edit or review '+item.draftPath
            review.onclick=()=>{
                if(repo.value!==item.repository) return statusText('Select the original repository to review this draft.')
                if(!openEditor(null,item.text)) return
                path.value=item.draftPath.slice(5)
                draft.value=item.answer
                el('brief').value=''
                el('briefLabel').textContent='Optional changes to this draft'
                el('docHeading').textContent='Review '+item.draftPath
                statusText('Edit the name or Markdown, then review. Only Apply writes the file.')
                path.focus()
            }
            answer.append(review)
        }
        if (item.stats) {
            const info = document.createElement('small')
            info.textContent = describeStats(item.stats)
            answer.append(info)
        }
        if (item.sources?.length) {
            const sources = document.createElement('small')
            sources.textContent = 'Sources '
            for (const name of item.sources) {
                const ref=item.citations?.find(c=>c.path===name)
                const button=document.createElement('button')
                button.textContent=name+(ref?' · lines '+ref.line+'–'+ref.endLine:'')
                button.onclick=()=>run(async()=>{
                    if (item.repository!==repo.value) throw new Error('Select the original root folder first.')
                    const entry=treeEntries.find(f=>!f.directory && f.path===name)
                    if (!entry) throw new Error('Source unavailable. Refresh the files list.')
                    const file=await api(base()+'/files/'+entry.id)
                    if (ref && file.version!==ref.version) throw new Error('Source changed since this answer. Ask again for current evidence.')
                    el('title').textContent=button.textContent
                    el('source').textContent=ref?file.text.split('\n').slice(ref.line-1,ref.endLine).join('\n'):file.text
                    el('attach').onclick=()=>attachSaved(file,el('reader'))
                    el('fromFile').hidden=true
                    relatedFiles(file)
                    el('reader').showModal()
                })
                sources.append(button)
            }
            answer.append(sources)
        }
    } else {
        bubble('Apply result · ' + folder,item.text)
    }
}
async function addChatItem(item) {
    const entry = {...item,repository:repo.value}
    chatItems.push(entry)
    showChatItem(entry)
    await autosave()
}
function resetConversation() {
    chatItems = []
    savedChat = null
    dirty = false
    el('instructions').value = el('prompt').value = ''
    el('conversation').querySelectorAll('article').forEach(x => x.remove())
    el('welcome').hidden = false
    clearAttachments()
    chatHeading()
}
function allowReplace() {
    return (!dirty && !el('prompt').value) || confirm('Leave this chat and discard unsaved changes and unsent text?')
}
el('clear').onclick = () => {
    if (!allowReplace()) return
    resetConversation()
    statusText('New chat · ' + rootLabel(repo.value))
    el('prompt').focus()
}
async function selectRoot() {
    const changed = repo.value !== activeRoot
    if (changed && (draft.value || path.value || el('brief').value) &&
        !confirm('Switch root folder and discard the open Markdown draft? Your chat stays open.')) {
        repo.value = activeRoot
        return statusText('Root folder unchanged.')
    }
    if (changed) {
        resetDraft()
        clearAttachments()
        activeRoot = repo.value
        if (chatItems.some(item => item.kind === 'turn')) await addChatItem({kind:'folder',text:''})
        else {
            chatItems = []
            el('conversation').querySelectorAll('article').forEach(x => x.remove())
            el('welcome').hidden = false
            chatHeading()
        }
    }
    try { sessionStorage.setItem('selectedRoot',repo.value) } catch { /* Optional. */ }
    await refresh()
}
repo.onchange = () => run(selectRoot)
el('addRoot').onclick = () => {
    el('rootError').textContent = el('rootPath').value = ''
    el('grantUpdates').checked = el('grantDocs').checked = false
    el('rootDialog').showModal()
    el('rootPath').focus()
}
el('rootForm').onsubmit = event => {
    event.preventDefault()
    run(async () => {
        const root = el('rootPath').value.trim().replace(/^"(.*)"$/, '$1')
        let result
        try {
            result = await api('/workspaces','POST',{path:root,createDocs:el('grantDocs').checked,updateDocs:el('grantUpdates').checked})
        } catch (e) {
            el('rootError').textContent = e.message
            return
        }
        let option = Array.from(repo.options).find(o => o.value === result.id)
        if (!option) {
            option = new Option(result.root,result.id)
            repo.add(option)
        }
        option.title = option.dataset.folder = result.root
        option.dataset.name = result.name
        option.dataset.create = String(result.createDocs)
        option.dataset.update = String(result.updateDocs)
        repo.value = result.id
        el('rootDialog').close()
        await selectRoot()
    },true)
}

let renameTarget
function renameDialog(summary) {
    renameTarget = summary
    el('chatTitle').value = summary.title
    el('renameError').textContent = ''
    el('renameDialog').showModal()
    el('chatTitle').select()
}
el('renameChat').onclick = () => renameDialog(savedChat)
el('renameForm').onsubmit = event => {
    event.preventDefault()
    run(async () => {
        const title = el('chatTitle').value.trim()
        if (!title) return el('renameError').textContent = 'Choose a name for this chat.'
        try {
            const updated = await api('/chats/' + renameTarget.id,'PATCH',{title,revision:renameTarget.revision})
            if (savedChat?.id === updated.id && savedChat.revision === renameTarget.revision) {
                savedChat = updated
                chatHeading()
            }
            el('renameDialog').close()
            if (el('chatDialog').open) await listChats()
            statusText('Renamed chat · ' + title)
        } catch (e) { el('renameError').textContent = e.message }
    },true)
}

async function resumeLink() {
    const link = new URLSearchParams(location.hash.slice(1))
    const root = link.get('root'), id = link.get('chat')
    if (!root) return
    history.replaceState(null,'',location.pathname)
    if (!Array.from(repo.options).some(o=>o.value===root)) throw new Error('Root unavailable to this account.')
    repo.value = activeRoot = root
    try { sessionStorage.setItem('selectedRoot',root) } catch { /* Storage may be disabled. */ }
    await refresh()
    if (!id) return
    if (!/^[0-9a-f-]{36}$/i.test(id)) throw new Error('Invalid conversation link.')
    const loaded = await api('/chats/'+id)
    chatItems = loaded.content.items
    savedChat = {id,title:loaded.content.title,revision:loaded.content.revision,home:chatItems[0].repository}
    el('instructions').value = loaded.content.instructions
    chatItems.forEach(showChatItem)
    chatHeading()
    if (chatItems.at(-1)?.repository !== root) await addChatItem({kind:'folder',text:''})
}
async function listChats() {
    const entries = await api('/chats')
    el('chatList').replaceChildren()
    el('chatStatus').textContent = entries.length ? 'Opening a chat keeps your current root folder.' : 'No saved chats yet.'
    for (const summary of entries) {
        const row = document.createElement('div')
        row.className = 'row'
        const open = document.createElement('button')
        open.textContent = summary.title
        const details = document.createElement('small')
        details.textContent = new Date(summary.saved).toLocaleString() + ' · ' + chatFolder(summary.home,summary.legacy)
        open.append(details)
        open.onclick = () => run(async () => {
            if (!allowReplace()) return
            try {
                const loaded = await api('/chats/' + summary.id)
                resetConversation()
                savedChat = {...summary,title:loaded.content.title,revision:loaded.content.revision}
                el('instructions').value = loaded.content.instructions
                chatItems = loaded.content.items
                el('chatDialog').close()
                chatItems.forEach(showChatItem)
                chatHeading()
                if (chatItems.at(-1)?.repository !== repo.value) await addChatItem({kind:'folder',text:''})
                statusText('Opened ' + savedChat.title + ' · ' + rootLabel(repo.value))
            } catch (e) { el('chatStatus').textContent = e.message }
        })
        const rename = document.createElement('button')
        rename.textContent = 'Rename'
        rename.onclick = () => renameDialog(summary)
        const remove = document.createElement('button')
        remove.textContent = 'Delete'
        remove.onclick = () => run(async () => {
            if (!confirm('Delete the saved chat “' + summary.title + '”? This cannot be undone.')) return
            try {
                await api('/chats/' + summary.id + '?revision=' + summary.revision,'DELETE')
                if (savedChat?.id === summary.id) {
                    resetConversation()
                    el('welcome').hidden = false
                }
                await listChats()
                statusText('Saved chat deleted.')
            } catch (e) { el('chatStatus').textContent = e.message }
        },true)
        row.append(open, rename, remove)
        el('chatList').append(row)
    }
}
el('openChats').onclick = () => run(async () => {
    await listChats()
    el('chatDialog').showModal()
    statusText('Saved chats are protected for your Windows account.')
})
