using Assistant;

public record DictationKey(Guid Id);
public record DictationInsert(Guid Id,string Text,bool Unavailable=false);

// One instance per authenticated account. Nothing is written to a file or chat.
public sealed class DictationInbox
{
    sealed class Slot
    {
        public readonly TaskCompletionSource<DictationInsert> Result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Listening;
    }
    readonly Dictionary<Guid,Slot> slots=[];
    readonly Lock gate=new();

    public DictationKey Start()
    {
        var id=Guid.NewGuid();
        lock (gate)
        {
            if(slots.Count>=8) throw new Failure(429);
            slots.Add(id,new());
        }
        _=Expire(id);
        return new(id);
    }

    async Task Expire(Guid id)
    {
        await Task.Delay(TimeSpan.FromMinutes(4));
        lock (gate)
            if(slots.Remove(id,out var slot)) slot.Result.TrySetException(new Failure(410));
    }

    public async Task<DictationInsert> Wait(Guid id,CancellationToken token)
    {
        Slot slot;
        lock (gate)
        {
            if (!slots.TryGetValue(id,out slot!) || slot.Listening) throw new Failure(404);
            slot.Listening=true;
        }
        try {return await slot.Result.Task.WaitAsync(token);}
        finally {lock (gate) slots.Remove(id);}
    }

    public object Insert(DictationInsert input)
    {
        if(input.Text is not {Length:<=8000} || (input.Unavailable && input.Text.Length>0)) throw new Failure(400);
        lock (gate)
            if (!slots.TryGetValue(input.Id,out var slot) || !slot.Result.TrySetResult(input)) throw new Failure(404);
        return new {accepted=true};
    }
}
