function describeStats(stats) {
    const time = new Date(stats.started).toLocaleString()
    const duration = (stats.elapsedMs / 1000).toFixed(2) + ' s'
    const u = stats.usage
    if (!u) return [time, duration].join(' · ')
    const remaining = Math.max(0,u.capacity - u.input - u.output)
    return [time, duration, u.input + ' input', (u.estimated ? '≈' : '') + u.output + ' output',
        (u.estimated ? '≈' : '') + remaining + ' of ' + u.capacity + ' tokens free'].join(' · ')
}

async function inspectContext() {
    if (!repo.value || !selection) return statusText('Select a root and a model first.')
    const doc = el('docs').open
    const files = await api(base() + '/context')
    const sections = []
    function show(name, text) {
        if (text?.trim()) sections.push(name + '\n' + text.trim())
    }
    show('System · Web/.codeassistant/context/system.md', files.system)
    show('Root · ' + files.rootPath, files.root)
    if (doc) {
        const template = templates[templateIndex]
        if (template) {
            show(template.displayName, template.instructions)
            show('Template context', template.context)
        }
    }
    show('Chat instructions', el('instructions').value)
    for (const turn of recentHistory())
        show('Recent turn', turn.question.slice(0,360) + '\n' + turn.answer.slice(0,550))
    if (doc) {
        if (documentSource) {
            const file = await api(base() + '/files/' + documentSource.file)
            show('Source · ' + file.path, file.text.slice(0,4500))
        }
        show('Markdown',draft.value)
        show('Request',el('brief').value)
    } else {
        show('Request',el('prompt').value)
        show('Attached files',[...attached.keys()].join('\n'))
    }
    const text = sections.join('\n\n')
    const options = doc ? draftSelection() : selection
    const g = options.generation
    const estimated = Math.ceil(text.length / 4)
    const free = g.context - estimated - g.maxTokens
    el('contextBudget').textContent = modelLabel(options) + ' · ' + g.context + ' tokens · ' +
        g.maxTokens + ' reserved for output · about ' + estimated + ' shown here · ' +
        (free < 0 ? 'May exceed the window by ' + -free : 'about ' + free + ' remaining')
    el('contextBudget').classList.toggle('error', free < 0)
    el('contextBody').textContent = text
    el('rootContextPath').textContent = onDisk(files.rootPath)
    el('contextDialog').showModal()
}
el('showContext').onclick = el('draftContext').onclick = () => run(inspectContext)
