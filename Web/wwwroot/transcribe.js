import { pipeline, env } from '/speech/transformers.min.js'

env.allowRemoteModels = false
env.allowLocalModels = true
env.localModelPath = '/speech/'
env.useBrowserCache = false
env.backends.onnx.wasm.wasmPaths = '/speech/'
env.backends.onnx.wasm.numThreads = 1
let recognizer, loaded
self.onmessage = async ({data}) => {
    try {
        if (data.model !== loaded) {
            await recognizer?.dispose()
            recognizer = await pipeline('automatic-speech-recognition', data.model, {quantized:true,
                progress_callback:p => {
                    if (p.status === 'progress') self.postMessage({progress:'Loading speech · '+Math.round(p.progress)+'%'})
                }
            })
            loaded = data.model
        }
        if (!data.pcm) return self.postMessage({ready:true})
        self.postMessage({progress:'Transcribing…'})
        const result = await recognizer(data.pcm, {chunk_length_s: 25, stride_length_s: 4})
        self.postMessage({text:result.text.trim()})
    } catch (error) {
        self.postMessage({error:true})
    }
}
