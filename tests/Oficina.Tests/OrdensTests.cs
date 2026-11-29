using Oficina.Aplicacao;
using Oficina.Dominio;
using Xunit;

namespace Oficina.Tests;

/// <summary>Testes dos casos de uso com portas falsas, sem banco nem HTTP.</summary>
public sealed class OrdensTests
{
    private readonly DadosEmMemoria dados = new();
    private readonly NotificadorFalso notificador = new();
    private readonly Ordens ordens;
    private readonly Servico servico = new("Troca de óleo", 80);
    private readonly Material filtro = new("Filtro", TipoMaterial.Peca, 40);

    public OrdensTests()
    {
        ordens = new(dados, notificador, new RelogioFixo(new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero)));
        filtro.AjustarSaldo(5);
        dados.Servicos.Add(servico);
        dados.Materiais.Add(filtro);
    }

    private AbrirOrdem NovaOrdem(string documento = "52998224725", string placa = "ABC1D23", string? email = "ana@exemplo.com") =>
        new(new(documento, "Ana", email), new(placa, "Fiat", "Uno", 2015), [servico.Id],
            [new MaterialSolicitado(filtro.Id, 2)]);

    [Fact]
    public async Task Abrir_cria_cliente_e_veiculo_e_avisa_por_email()
    {
        var aberta = await ordens.Abrir(NovaOrdem(), default);

        Assert.Single(dados.Clientes);
        Assert.Single(dados.Veiculos);
        Assert.Equal(64, aberta.CodigoAcompanhamento.Length);
        Assert.Equal(StatusOrdem.Recebida, aberta.Ordem.Status);
        Assert.Equal(StatusOrdem.Recebida, Assert.Single(notificador.Enviadas).Status);
    }

    [Fact]
    public async Task Abrir_reaproveita_cliente_e_veiculo_existentes()
    {
        await ordens.Abrir(NovaOrdem(), default);
        await ordens.Abrir(NovaOrdem(), default);
        Assert.Single(dados.Clientes);
        Assert.Single(dados.Veiculos);
        Assert.Equal(2, dados.Ordens.Count);
    }

    [Fact]
    public async Task Abrir_recusa_placa_de_outro_cliente_e_material_inexistente()
    {
        await ordens.Abrir(NovaOrdem(), default);
        await Assert.ThrowsAsync<RegraViolada>(() => ordens.Abrir(NovaOrdem(documento: "11144477735"), default));
        var semMaterial = NovaOrdem(placa: "XYZ9876") with { Materiais = [new(Guid.NewGuid(), 1)] };
        await Assert.ThrowsAsync<NaoEncontrado>(() => ordens.Abrir(semMaterial, default));
    }

    [Fact]
    public async Task Orcamento_usa_pecas_da_abertura_e_webhook_aprova_uma_vez()
    {
        var id = (await ordens.Abrir(NovaOrdem(), default)).Ordem.Id;
        await ordens.Diagnosticar(id, default);
        var orcada = await ordens.Orcar(id, new(null, null), default);
        Assert.Equal(160, orcada.Orcamentos[^1].Total);

        var aprovacao = new NotificacaoOrcamento(id, 1, true, "app");
        Assert.Equal(StatusOrdem.EmExecucao, (await ordens.ReceberNotificacaoOrcamento(aprovacao, default)).Status);
        Assert.Equal(StatusOrdem.EmExecucao, (await ordens.ReceberNotificacaoOrcamento(aprovacao, default)).Status);
        Assert.Equal(2, filtro.Reservado);
        await Assert.ThrowsAsync<EntradaInvalida>(() =>
            ordens.ReceberNotificacaoOrcamento(aprovacao with { Aprovado = null }, default));
    }

    [Fact]
    public async Task Cliente_sem_email_nao_recebe_aviso_e_status_e_consultavel()
    {
        var id = (await ordens.Abrir(NovaOrdem(email: null), default)).Ordem.Id;
        await ordens.Diagnosticar(id, default);
        Assert.Empty(notificador.Enviadas);
        Assert.Equal(StatusOrdem.EmDiagnostico, (await ordens.ConsultarStatus(id, default)).Status);
        await Assert.ThrowsAsync<EntradaInvalida>(() => ordens.Listar(null, 0, 20, default));
    }

    private sealed class RelogioFixo(DateTimeOffset agora) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => agora;
    }

    private sealed class NotificadorFalso : INotificadorStatus
    {
        public List<NotificacaoStatus> Enviadas { get; } = [];

        public Task Notificar(NotificacaoStatus notificacao, CancellationToken ct)
        {
            Enviadas.Add(notificacao);
            return Task.CompletedTask;
        }
    }

    private sealed class DadosEmMemoria : IDadosOrdens
    {
        public List<Cliente> Clientes { get; } = [];
        public List<Veiculo> Veiculos { get; } = [];
        public List<Servico> Servicos { get; } = [];
        public List<Material> Materiais { get; } = [];
        public List<OrdemServico> Ordens { get; } = [];

        public Task<Cliente?> BuscarCliente(Documento documento, CancellationToken ct) =>
            Task.FromResult(Clientes.SingleOrDefault(x => x.Documento == documento));
        public Task<Cliente?> BuscarClientePorId(Guid id, CancellationToken ct) =>
            Task.FromResult(Clientes.SingleOrDefault(x => x.Id == id));
        public Task<Veiculo?> BuscarVeiculo(Placa placa, CancellationToken ct) =>
            Task.FromResult(Veiculos.SingleOrDefault(x => x.Placa == placa));
        public Task<Servico[]> BuscarServicos(Guid[] ids, CancellationToken ct) =>
            Task.FromResult(Servicos.Where(x => ids.Contains(x.Id)).ToArray());
        public Task<Material[]> BuscarMateriais(Guid[] ids, CancellationToken ct) =>
            Task.FromResult(Materiais.Where(x => ids.Contains(x.Id)).ToArray());
        public Task<OrdemServico?> BuscarOrdem(Guid id, CancellationToken ct) =>
            Task.FromResult(Ordens.SingleOrDefault(x => x.Id == id));
        public Task<OrdemResumo[]> ListarFila(StatusOrdem? status, int pagina, int tamanho, CancellationToken ct) =>
            Task.FromResult(Ordens.Where(x => status is null ? FilaDeAtendimento.EstaNaFila(x.Status) : x.Status == status)
                .OrderBy(x => FilaDeAtendimento.Prioridade(x.Status) ?? 5).ThenBy(x => x.CriadaEm)
                .Select(x => new OrdemResumo(x.Id, x.ClienteId, x.VeiculoId, x.Status, x.CriadaEm)).ToArray());
        public void Adicionar(Cliente cliente) => Clientes.Add(cliente);
        public void Adicionar(Veiculo veiculo) => Veiculos.Add(veiculo);
        public void Adicionar(OrdemServico ordem) => Ordens.Add(ordem);
        public Task Salvar(CancellationToken ct) => Task.CompletedTask;
    }
}
