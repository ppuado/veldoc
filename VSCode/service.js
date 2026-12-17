const {workspace}=require('vscode')
const {spawn}=require('node:child_process')
const path=require('node:path')
const fs=require('node:fs')
const config=workspace.getConfiguration('codeassistant')
// Ignore workspace settings for all connection and launch decisions.
const port=config.inspect('port')?.globalValue ?? 7143
if (!Number.isInteger(port)||port<1024||port>65535) throw new Error('Invalid HTTPS port.')
const origin='https://localhost:'+port
const dotnet=path.join(process.env.ProgramFiles,'dotnet','dotnet.exe')
const bridge=path.join(__dirname,'bin','Bridge.dll')
const codes={
    400:'Check the prompt, model and Markdown name.',
    403:'Check your Windows sign-in and root folder permissions.',
    404:'The file, review or chat is unavailable. Refresh the context.',
    409:'The document or chat changed. Compare the latest document or reopen the chat.',
    410:'This request expired. Please try again.',
    413:'The model context or request is too large. Shorten your input.',
    429:'The model is busy. Try again shortly.',
    503:'Check installed models in CodeAssistant.'
}
function failure(status) {
    return Object.assign(new Error(codes[status] || 'Check the local service, trusted HTTPS certificate and .NET 10 runtime.'),{status})
}
function api(route,method='GET',body,signal,notify) {
    return new Promise((resolve,reject)=>{
        signal?.throwIfAborted()
        const child=spawn(dotnet,[bridge,String(port)],
            {cwd:__dirname,windowsHide:true,signal})
        child.stderr.resume()
        const fail=()=>reject(signal?.aborted?new Error('Request cancelled.'):failure(0))
        child.on('error',fail)
        child.stdin.on('error',fail)
        let buffer='',final
        child.stdout.setEncoding('utf8')
        child.stdout.on('data',chunk=>{
            buffer+=chunk
            if (!notify) return
            let pos
            while ((pos=buffer.indexOf('\n'))!==-1) {
                const line=buffer.slice(0,pos)
                buffer=buffer.slice(pos+1)
                try {
                    const frame=JSON.parse(line)
                    if (frame.error) reject(failure(frame.error))
                    if (frame.partial!==undefined) notify(frame.partial)
                    if (frame.result) final=frame.result
                } catch {fail()}
            }
        })
        child.on('close',code=>{
            if (code===1) return reject(failure(Number(buffer)))
            if (code===3) return reject(failure(-1))
            if (code!==0 || (notify && !final)) return fail()
            try {resolve(final ?? (buffer?JSON.parse(buffer):null))} catch {fail()}
        })
        child.stdin.end(JSON.stringify({path:route,method,body}))
    })
}

let starting
async function start() {
    // Never derive an executable, arguments or working directory from the open folder.
    const directory=path.join(process.env.LOCALAPPDATA,'CodeAssistant','Server')
    const exe=path.join(directory,'Web.exe')
    if (!fs.existsSync(exe)) throw new Error('Start CodeAssistant or run VSCode\\Install-Server.ps1 from the application source.')
    const child=spawn(exe,[],{cwd:directory,detached:true,stdio:'ignore',windowsHide:true})
    let failed=false
    child.on('error',()=>failed=true)
    child.unref()
    for (let i=0;i<25 && !failed;i++) {
        await new Promise(r=>setTimeout(r,400))
        try {await api('workspaces');return}
        catch(error) {if (error.status!==-1) throw error}
    }
    throw new Error('Could not start the installed CodeAssistant service.')
}
async function connect(root) {
    const match=()=>api('workspaces/match','POST',[root.uri.fsPath])
    try {return await match()}
    catch (error) {
        if (error.status!==-1 || port!==7143 || !workspace.isTrusted || config.inspect('autoStart')?.globalValue===false) throw error
        starting??=start().finally(()=>starting=undefined)
        await starting
        return match()
    }
}
module.exports={api,connect,origin}
