const assert = require('node:assert/strict')
const vscode = require('vscode')

async function run() {
    const extension = vscode.extensions.getExtension('veldoc.veldoc-codeassistant')
    assert.ok(extension, 'CodeAssistant is missing')
    const sidebar=await extension.activate()
    assert.equal(extension.packageJSON.contributes.viewsContainers.secondarySidebar[0].id,'codeassistant')
    const commands=await vscode.commands.getCommands(true)
    for (const name of ['check','open','file','selection','microphone'])
        assert.ok(commands.includes('codeassistant.'+name))
    const folder=vscode.workspace.workspaceFolders[0]
    const doc=await vscode.workspace.openTextDocument(vscode.Uri.joinPath(folder.uri,'Report.sql'))
    const editor=await vscode.window.showTextDocument(doc)
    if(process.env.VELDOC_SPEECH_TEST) {
        await require('./speech')(sidebar)
        for(let i=0;i<60 && !sidebar.visible;i++) await new Promise(r=>setTimeout(r,100))
        assert.ok(sidebar.visible && !sidebar.bound)
        require('node:fs').writeFileSync(process.env.VELDOC_TEST_REPORT,'passed')
        return
    }
    if(process.env.VELDOC_REGISTRATION_TEST) {
        await require('./registration')(sidebar)
        require('node:fs').writeFileSync(process.env.VELDOC_TEST_REPORT,'passed')
        return
    }
    assert.equal(await vscode.commands.executeCommand('codeassistant.check'),true)
    editor.selection=new vscode.Selection(0,0,0,6)
    const opened=await vscode.commands.executeCommand('codeassistant.selection')
    assert.notEqual(opened,false,'Selection request failed')
    for (let attempt=0;attempt<180;attempt++){
        if(sidebar.visible && sidebar.bound) {
            assert.ok(!vscode.window.tabGroups.all.flatMap(g=>g.tabs).some(t=>t.label.includes('CodeAssistant')))
            if (process.env.VELDOC_FIXTURE) await require('./workflow')(extension,editor)
            console.log('Connected, selected SQL and opened the secondary sidebar')
            if (process.env.VELDOC_TEST_REPORT)
                require('node:fs').writeFileSync(process.env.VELDOC_TEST_REPORT,'passed')
            return
        }
        await new Promise(resolve=>setTimeout(resolve,100))
    }
    assert.fail('Sidebar did not connect. Visible = '+sidebar.visible)
}
module.exports={run}
