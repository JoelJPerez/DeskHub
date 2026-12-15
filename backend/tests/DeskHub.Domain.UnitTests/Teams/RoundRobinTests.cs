using DeskHub.Domain.Teams;
using DeskHub.Domain.Users;

namespace DeskHub.Domain.UnitTests.Teams;

public sealed class RoundRobinTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 14, 8, 0, 0, TimeSpan.Zero);
    private static readonly Guid A = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid B = Guid.Parse("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid C = Guid.Parse("00000000-0000-0000-0000-00000000000c");

    [Fact]
    public void EligeAlQueLlevaMasTiempoSinAsignaciones() =>
        RoundRobin.PickNext([Agente(A, T0.AddHours(2)), Agente(B, T0), Agente(C, T0.AddHours(1))]).Should().Be(B);

    [Fact]
    public void QuienNuncaRecibioUnTicket_VaPrimero() =>
        RoundRobin.PickNext([Agente(A, T0), Agente(B, null)]).Should().Be(B);

    [Fact]
    public void Empate_SeResuelvePorUserId() =>
        RoundRobin.PickNext([Agente(C, null), Agente(B, null), Agente(A, null)]).Should().Be(A);

    [Fact]
    public void OmiteNoDisponibles_Inactivos_YNoAgentes() =>
        RoundRobin.PickNext(
        [
            new RoundRobinCandidate(A, IsAvailable: false, IsActive: true, Role.Agent, null),
            new RoundRobinCandidate(B, IsAvailable: true, IsActive: false, Role.Agent, null),
            new RoundRobinCandidate(Guid.Empty, IsAvailable: true, IsActive: true, Role.Customer, null),
            new RoundRobinCandidate(C, IsAvailable: true, IsActive: true, Role.Admin, T0),
        ]).Should().Be(C);

    [Fact]
    public void SinCandidatos_DevuelveNull()
    {
        RoundRobin.PickNext([]).Should().BeNull();
        RoundRobin.PickNext([new RoundRobinCandidate(A, IsAvailable: false, IsActive: true, Role.Agent, null)]).Should().BeNull();
    }

    [Fact]
    public void Rota_A_B_C_A()
    {
        var ultimo = new Dictionary<Guid, DateTimeOffset?> { [A] = null, [B] = null, [C] = null };
        var elegidos = new List<Guid>();

        for (var i = 0; i < 4; i++)
        {
            var next = RoundRobin.PickNext(ultimo.Select(kv => Agente(kv.Key, kv.Value)))!.Value;
            elegidos.Add(next);
            ultimo[next] = T0.AddMinutes(i);
        }

        elegidos.Should().Equal(A, B, C, A);
    }

    private static RoundRobinCandidate Agente(Guid id, DateTimeOffset? last) => new(id, IsAvailable: true, IsActive: true, Role.Agent, last);
}
