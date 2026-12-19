namespace RainMeadow
{
    public interface ResolvableEvent
    {
        public void Resolve(GenericResult genericResult);
    }

    public abstract class GenericResult : ResultEvent
    {
        public GenericResult() { }

        public GenericResult(OnlineEvent referencedEvent) : base(referencedEvent) { }

        public override void Process()
        {
            // An acknowledgement can arrive after the request was aborted during disconnect.
            if (referencedEvent is ResolvableEvent request) request.Resolve(this);
        }

        public class Ok : GenericResult
        {
            public Ok() { }
            public Ok(ResolvableEvent resolvableEvent) : base((OnlineEvent)resolvableEvent) { }

            public override EventTypeId eventType => EventTypeId.GenericResultOk;
        }
        public class Fail : GenericResult
        {
            public Fail() { }
            public Fail(ResolvableEvent resolvableEvent) : base((OnlineEvent)resolvableEvent) { }
            public override EventTypeId eventType => EventTypeId.GenericResultFail;
        }
        public class Error : GenericResult
        {
            public Error() { }
            public Error(ResolvableEvent resolvableEvent) : base((OnlineEvent)resolvableEvent) { }

            public override EventTypeId eventType => EventTypeId.GenericResultError;
        }
    }
}