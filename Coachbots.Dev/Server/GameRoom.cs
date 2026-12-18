using Coachbots.Api;
using Coachbots.Net;
using Coachbots.Sim;

namespace Coachbots.Server
{
    /// <summary>
    /// A room as connections and the lobby see it: the arena's <see cref="Room"/> or SALVO's <see cref="SalvoRoom"/>.
    /// Requests return an error for the player, or null when done; a request for the other game's feature says so.
    /// </summary>
    public interface IGameRoom
    {
        string Id { get; }
        bool Closed { get; }
        RoomInfo Info();
        void Add(Connection c, int seat = -1);
        void Remove(Connection c);

        string TakeSeat(Connection c, int seat);
        string LeaveSeat(Connection c);
        string PickBot(Connection c, string bot);
        string SetReady(Connection c, bool ready);
        string UpdateConfig(Connection c, RoomConfig config);
        string Start(Connection c);
        string Order(Connection c, string words);
        string VoteRematch(Connection c, bool yes);

        // The arena's
        string SlowMo(Connection c, bool on);
        string PressButton(Connection c, OrderButton b);
        string UseAbility(Connection c);
        string PickAbility(Connection c, AbilityType a);
        string CoachNote(Connection c, string note);
        string CancelCoach(Connection c);

        // SALVO's
        string SalvoPickItem(Connection c, SalvoItem item);
        string SalvoBuy(Connection c, SalvoItem item);
        void SalvoHold(Connection c, bool on);
        void SalvoResync(Connection c);
        string SalvoSkip(Connection c);
    }
}
