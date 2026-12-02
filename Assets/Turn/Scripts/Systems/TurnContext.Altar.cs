using Turn.Core;

namespace Turn.Systems
{
    public sealed partial class TurnContext
    {
        public IAltarSystem Altars { get; internal set; }
    }
}
