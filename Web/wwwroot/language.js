import {pipeline,env,TextStreamer} from '/browser/transformers.min.js'
import {loadGraph,loadPhiGpuGraph} from '/onnx.js'
env.allowRemoteModels = false
env.allowLocalModels = true
env.localModelPath = '/browser/'
env.useBrowserCache = false
env.backends.onnx.wasm.wasmPaths = '/browser/'
env.backends.onnx.wasm.numThreads = 1
let generator
self.onmessage = async ({data:{selection,input,folder,phi,dtype,stream}}) => {
    try {
        if (!generator) {
            // The WebGPU MHA export has native FP16 cache and external shards.
            // Only the older Q4 graphs need the WASM heap adaptations.
            const path='/browser/'+folder+'/onnx/model_'+dtype+'.onnx'
            const graph=dtype==='q4f16' ? await loadPhiGpuGraph(path) :
                await loadGraph(path,p=>self.postMessage({progress:'Loading Q4 · '+p+'%'}),phi)
            env.useCustomCache=true
            env.customCache={match:async key=>key===path ? new Response(graph.bytes) : undefined,put:async()=>{}}
            generator = await pipeline('text-generation',folder,{
                device:selection.provider,dtype,local_files_only:true,
                // Avoid a second packed weight set during creation of the large WASM session.
                session_options:{
                    externalData:graph?.externalData,enableCpuMemArena:false,enableMemPattern:false,graphOptimizationLevel:'disabled',
                    extra:{session:{disable_prepacking:'1'}}
                },
                progress_callback:p => {
                    if (p.status === 'progress') self.postMessage({progress:'Loading ' + p.file + ' · ' + Math.round(p.progress)+'%'})
                }
            })
            env.useCustomCache=false
            env.customCache=null
            if (graph?.externalData) graph.externalData.length=0
        }
        if (!input) return self.postMessage({text:'Loaded on browser ' + selection.provider})
        const g = selection.generation
        const inputTokens = Number(generator.tokenizer(input).input_ids.size)
        if (inputTokens + g.maxTokens > g.context)
            return self.postMessage({contextLimit:true,error:'Context exceeded. '+inputTokens+' input + '+g.maxTokens+' reserved > '+g.context+'. Shorten the input or increase context.'})
        self.postMessage({progress:'Generating on this device…'})
        let partial=''
        const streamer = stream ? new TextStreamer(generator.tokenizer,{
            skip_prompt:true,skip_special_tokens:true,
            callback_function:chunk=>{partial+=chunk;self.postMessage({partial})}
        }) : undefined
        const result = await generator(input,{streamer,max_new_tokens:g.maxTokens,return_full_text:false,
            repetition_penalty:g.repetitionPenalty,do_sample:g.temperature>0,
            ...(g.temperature>0 ? {temperature:g.temperature,top_p:g.topP,top_k:g.topK} : {})})
        const text = result[0].generated_text.trim()
        const output = Number(generator.tokenizer(text,{add_special_tokens:false}).input_ids.size)
        self.postMessage({text,usage:{input:inputTokens,output,capacity:g.context,reserved:g.maxTokens,estimated:true}})
    } catch (error) {
        const memory = /out of memory|allocation|memory access|array buffer|allocate/i.test(error?.message)
        self.postMessage({error:memory ? 'Insufficient memory. Close other tabs or choose a server model.' :
            'Browser runtime failed. Check SHA256, compatible device features and available memory.'})
    }
}
