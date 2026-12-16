const assert = require('node:assert/strict')
const vscode = require('vscode')

async function run() {
    const extension = vscode.extensions.getExtension('veldoc.veldoc-codeassistant')
    assert.ok(extension, 'CodeAssistant is missing')
    await extension.activate()
    const commands=await vscode.commands.getCommands(true)
    for (const name of ['check','open','file','selection','microphone'])
        assert.ok(commands.includes('codeassistant.'+name))
    const folder=vscode.workspace.workspaceFolders[0]
    const doc=await vscode.workspace.openTextDocument(vscode.Uri.joinPath(folder.uri,'Report.sql'))
    const editor=await vscode.window.showTextDocument(doc)
    assert.equal(await vscode.commands.executeCommand('codeassistant.check'),true)
    editor.selection=new vscode.Selection(0,0,0,6)
    if (process.env.VELDOC_FIXTURE) await require('./workflow')(extension,editor)
    const opened=await vscode.commands.executeCommand('codeassistant.selection')
    assert.notEqual(opened,false,'Selection request failed')
    for (let attempt=0;attempt<50;attempt++){
        const tab=vscode.window.tabGroups.all.flatMap(g=>g.tabs).find(t=>t.label.includes('CodeAssistant'))
        if(tab) {
            console.log('Connected, selected SQL and opened CodeAssistant')
            if (process.env.VELDOC_TEST_REPORT)
                require('node:fs').writeFileSync(process.env.VELDOC_TEST_REPORT,'passed')
            return
        }
        await new Promise(resolve=>setTimeout(resolve,100))
    }
    assert.fail('Chat panel did not open')
}
module.exports={run}
