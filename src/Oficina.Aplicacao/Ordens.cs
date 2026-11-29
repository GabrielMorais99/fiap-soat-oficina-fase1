using System.Security.Cryptography;
using System.Text;
using Oficina.Dominio;

namespace Oficina.Aplicacao;

public sealed class NaoEncontrado(string mensagem) : Exception(mensagem);

/// <summary>Porta de persistência usada pelos casos de uso de ordens de serviço.</summary>
public interface IDadosOrdens
{
    Task<Cliente?> BuscarCliente(Documento documento, CancellationToken ct);
    Task<Cliente?> BuscarClientePorId(Guid id, CancellationToken ct);
    Task<Veiculo?> BuscarVeiculo(Placa placa, CancellationToken ct);
    Task<Servico[]> BuscarServicos(Guid[] ids, CancellationToken ct);
    Task<Material[]> BuscarMateriais(Guid[] ids, CancellationToken ct);
    Task<OrdemServico?> BuscarOrdem(Guid id, CancellationToken ct);
    Task<OrdemResumo[]> ListarFila(StatusOrdem? status, int pagina, int tamanho, CancellationToken ct);
    void Adicionar(Cliente cliente);
    void Adicionar(Veiculo veiculo);
    void Adicionar(OrdemServico ordem);
    Task Salvar(CancellationToken ct);
}

/// <summary>Porta de saída para avisar o cliente sobre mudanças de status.</summary>
public interface INotificadorStatus
{
    Task Notificar(NotificacaoStatus notificacao, CancellationToken ct);
}

public sealed record NotificacaoStatus(Guid OrdemId, string Destinatario, string NomeCliente,
    StatusOrdem Status, DateTimeOffset Em);

public sealed record DadosCliente(string Documento, string? Nome = null, string? Email = null);
public sealed record DadosVeiculo(string Placa, string? Marca = null, string? Modelo = null, int? Ano = null);
public sealed record AbrirOrdem(DadosCliente Cliente, DadosVeiculo Veiculo, Guid[] Servicos,
    MaterialSolicitado[]? Materiais = null);
public sealed record EmitirOrcamento(Guid[]? Servicos, MaterialSolicitado[]? Materiais);
public sealed record DecidirOrcamento(int Revisao, bool? Aprovar);
public sealed record NotificacaoOrcamento(Guid OrdemId, int Revisao, bool? Aprovado, string? Origem = null);

public sealed record OrdemResumo(Guid Id, Guid ClienteId, Guid VeiculoId, StatusOrdem Status, DateTimeOffset CriadaEm);
public sealed record StatusDaOrdem(Guid Id, StatusOrdem Status, DateTimeOffset AtualizadaEm);

public sealed record OrdemDetalhe(Guid Id, Guid ClienteId, Guid VeiculoId, StatusOrdem Status,
    DateTimeOffset CriadaEm, DateTimeOffset? InicioExecucaoEm, DateTimeOffset? FimExecucaoEm,
    Guid[] ServicosSolicitados, MaterialSolicitado[] MateriaisSolicitados, Orcamento[] Orcamentos, EventoOrdem[] Historico)
{
    public static OrdemDetalhe De(OrdemServico ordem) => new(ordem.Id, ordem.ClienteId, ordem.VeiculoId,
        ordem.Status, ordem.CriadaEm, ordem.InicioExecucaoEm, ordem.FimExecucaoEm,
        ordem.ServicosSolicitados, ordem.MateriaisSolicitados, ordem.Orcamentos, ordem.Historico);
}

public sealed record Acompanhamento(Guid Id, StatusOrdem Status, Orcamento? Orcamento, EventoOrdem[] Historico)
{
    public static Acompanhamento De(OrdemServico ordem) =>
        new(ordem.Id, ordem.Status, ordem.Orcamentos.LastOrDefault(), ordem.Historico);
}

public sealed record OrdemAberta(OrdemDetalhe Ordem, string CodigoAcompanhamento, string CaminhoAcompanhamento);

public sealed class Ordens(IDadosOrdens dados, INotificadorStatus notificador, TimeProvider relogio)
{
    private const int LimiteItens = 100;

    /// <summary>
    /// Abre a OS a partir dos dados do cliente, do veículo, dos serviços e das peças.
    /// Cliente e veículo são reaproveitados quando já existem e criados quando não existem.
    /// </summary>
    public async Task<OrdemAberta> Abrir(AbrirOrdem entrada, CancellationToken ct)
    {
        if (entrada.Cliente is null || entrada.Veiculo is null)
            throw new EntradaInvalida("Informe os dados do cliente e do veículo.");

        var agora = relogio.GetUtcNow();
        var cliente = await ObterOuCriarCliente(entrada.Cliente, ct);
        var veiculo = await ObterOuCriarVeiculo(entrada.Veiculo, cliente, agora, ct);

        var servicos = ValidarServicos(entrada.Servicos);
        await CarregarServicos(servicos, ct);
        var materiais = ValidarMateriais(entrada.Materiais);
        await CarregarMateriaisAtivos(materiais, ct);

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var ordem = new OrdemServico(cliente.Id, veiculo.Id, servicos, Hash(token), agora, materiais);
        dados.Adicionar(ordem);
        await dados.Salvar(ct);
        await Notificar(ordem, cliente, ct);
        return new(OrdemDetalhe.De(ordem), token, $"/api/acompanhar/{ordem.Id}");
    }

    public async Task<OrdemDetalhe> Detalhar(Guid id, CancellationToken ct) =>
        OrdemDetalhe.De(await Obter(id, ct));

    public async Task<StatusDaOrdem> ConsultarStatus(Guid id, CancellationToken ct)
    {
        var ordem = await Obter(id, ct);
        return new(ordem.Id, ordem.Status, ordem.AtualizadaEm);
    }

    /// <summary>
    /// Fila de atendimento: Em Execução, Aguardando Aprovação, Em Diagnóstico e Recebida, nessa ordem,
    /// com as mais antigas primeiro. Finalizadas e entregues ficam fora, salvo se pedidas pelo filtro.
    /// </summary>
    public Task<OrdemResumo[]> Listar(StatusOrdem? status, int pagina, int tamanho, CancellationToken ct)
    {
        if (pagina is < 1 or > 10_000 || tamanho is < 1 or > 100)
            throw new EntradaInvalida("Informe página de 1 a 10000 e tamanho de 1 a 100.");
        return dados.ListarFila(status, pagina, tamanho, ct);
    }

    public async Task<OrdemDetalhe> Diagnosticar(Guid id, CancellationToken ct)
    {
        var ordem = await Obter(id, ct);
        ordem.IniciarDiagnostico(relogio.GetUtcNow());
        return await SalvarENotificar(ordem, ct);
    }

    public async Task<OrdemDetalhe> Orcar(Guid id, EmitirOrcamento entrada, CancellationToken ct)
    {
        var ordem = await Obter(id, ct);
        var servicos = await CarregarServicos(ValidarServicos(entrada.Servicos ?? ordem.ServicosSolicitados), ct);
        var itens = servicos.Select(s => new ItemOrcamento(s.Id, TipoItem.Servico, s.Nome, 1, s.Preco)).ToList();

        var solicitados = ValidarMateriais(entrada.Materiais ?? ordem.MateriaisSolicitados);
        var materiais = await CarregarMateriaisAtivos(solicitados, ct);
        itens.AddRange(solicitados.Select(item =>
        {
            var material = materiais[item.MaterialId];
            return new ItemOrcamento(material.Id, TipoItem.Material, material.Nome, item.Quantidade, material.Preco);
        }));

        ordem.EmitirOrcamento(itens.ToArray(), relogio.GetUtcNow());
        return await SalvarENotificar(ordem, ct);
    }

    public async Task<Acompanhamento> Acompanhar(Guid id, string? token, CancellationToken ct) =>
        Acompanhamento.De(await ObterComToken(id, token, ct));

    /// <summary>Decisão tomada pelo próprio cliente com o código de acompanhamento.</summary>
    public async Task<Acompanhamento> Decidir(Guid id, string? token, DecidirOrcamento entrada, CancellationToken ct)
    {
        var ordem = await ObterComToken(id, token, ct);
        if (entrada.Aprovar is not bool aprovar) throw new EntradaInvalida("Informe se aprova o orçamento.");
        await AplicarDecisao(ordem, entrada.Revisao, aprovar, ct);
        return Acompanhamento.De(ordem);
    }

    /// <summary>
    /// Decisão recebida de um sistema externo (aplicativo, WhatsApp, e-mail) já autenticado pela assinatura.
    /// Reenvios da mesma decisão são aceitos sem alterar a ordem.
    /// </summary>
    public async Task<StatusDaOrdem> ReceberNotificacaoOrcamento(NotificacaoOrcamento entrada, CancellationToken ct)
    {
        if (entrada.Aprovado is not bool aprovar) throw new EntradaInvalida("Informe se o orçamento foi aprovado.");
        var ordem = await Obter(entrada.OrdemId, ct);
        if (!ordem.DecisaoJaRegistrada(entrada.Revisao, aprovar))
            await AplicarDecisao(ordem, entrada.Revisao, aprovar, ct);
        return new(ordem.Id, ordem.Status, ordem.AtualizadaEm);
    }

    public async Task<OrdemDetalhe> Finalizar(Guid id, CancellationToken ct)
    {
        var ordem = await Obter(id, ct);
        ordem.Finalizar(relogio.GetUtcNow());
        foreach (var (material, quantidade) in await MateriaisDoOrcamentoAtual(ordem, ct))
            material.BaixarReserva(quantidade);
        return await SalvarENotificar(ordem, ct);
    }

    public async Task<OrdemDetalhe> Entregar(Guid id, CancellationToken ct)
    {
        var ordem = await Obter(id, ct);
        ordem.Entregar(relogio.GetUtcNow());
        return await SalvarENotificar(ordem, ct);
    }

    private async Task AplicarDecisao(OrdemServico ordem, int revisao, bool aprovar, CancellationToken ct)
    {
        ordem.DecidirOrcamento(revisao, aprovar, relogio.GetUtcNow());
        if (aprovar)
        {
            foreach (var (material, quantidade) in await MateriaisDoOrcamentoAtual(ordem, ct))
                material.Reservar(quantidade);
        }
        await SalvarENotificar(ordem, ct);
    }

    private async Task<Cliente> ObterOuCriarCliente(DadosCliente entrada, CancellationToken ct)
    {
        var existente = await dados.BuscarCliente(new(entrada.Documento), ct);
        if (existente is not null) return existente;

        var novo = new Cliente(entrada.Nome, entrada.Documento, entrada.Email);
        dados.Adicionar(novo);
        return novo;
    }

    private async Task<Veiculo> ObterOuCriarVeiculo(DadosVeiculo entrada, Cliente cliente, DateTimeOffset agora,
        CancellationToken ct)
    {
        var existente = await dados.BuscarVeiculo(new(entrada.Placa), ct);
        if (existente is not null)
        {
            if (existente.ClienteId != cliente.Id)
                throw new RegraViolada("Esta placa já está cadastrada para outro cliente.");
            return existente;
        }

        if (entrada.Ano is not int ano) throw new EntradaInvalida("Informe o ano do veículo.");
        var novo = new Veiculo(cliente.Id, entrada.Placa, entrada.Marca, entrada.Modelo, ano, agora.Year);
        dados.Adicionar(novo);
        return novo;
    }

    private async Task<OrdemDetalhe> SalvarENotificar(OrdemServico ordem, CancellationToken ct)
    {
        await dados.Salvar(ct);
        var cliente = await dados.BuscarClientePorId(ordem.ClienteId, ct);
        if (cliente is not null) await Notificar(ordem, cliente, ct);
        return OrdemDetalhe.De(ordem);
    }

    /// <summary>
    /// O aviso acontece depois da gravação. Falha de envio não desfaz a mudança de status:
    /// o adaptador registra o erro e a consulta de status continua sendo a fonte da verdade.
    /// </summary>
    private Task Notificar(OrdemServico ordem, Cliente cliente, CancellationToken ct) =>
        cliente.Email is null
            ? Task.CompletedTask
            : notificador.Notificar(new(ordem.Id, cliente.Email.Valor, cliente.Nome, ordem.Status, ordem.AtualizadaEm), ct);

    private async Task<(Material Material, int Quantidade)[]> MateriaisDoOrcamentoAtual(OrdemServico ordem, CancellationToken ct)
    {
        var itens = ordem.Orcamentos[^1].Itens.Where(x => x.Tipo == TipoItem.Material).ToArray();
        var materiais = await dados.BuscarMateriais(itens.Select(x => x.ReferenciaId).ToArray(), ct);
        var porId = materiais.ToDictionary(x => x.Id);
        return itens.Select(x => (porId[x.ReferenciaId], x.Quantidade)).ToArray();
    }

    private async Task<OrdemServico> Obter(Guid id, CancellationToken ct) =>
        await dados.BuscarOrdem(id, ct) ?? throw new NaoEncontrado("Ordem de serviço não encontrada.");

    private async Task<OrdemServico> ObterComToken(Guid id, string? token, CancellationToken ct)
    {
        if (token is null || token.Length != 64) throw new NaoEncontrado("Acompanhamento não encontrado.");
        var ordem = await dados.BuscarOrdem(id, ct);
        if (ordem is null || !CryptographicOperations.FixedTimeEquals(
            Convert.FromHexString(ordem.TokenHash), Convert.FromHexString(Hash(token))))
            throw new NaoEncontrado("Acompanhamento não encontrado.");
        return ordem;
    }

    private async Task<Servico[]> CarregarServicos(Guid[] ids, CancellationToken ct)
    {
        var servicos = await dados.BuscarServicos(ids, ct);
        if (servicos.Length != ids.Length) throw new NaoEncontrado("Serviço ativo não encontrado.");
        var porId = servicos.ToDictionary(x => x.Id);
        return ids.Select(id => porId[id]).ToArray();
    }

    private async Task<Dictionary<Guid, Material>> CarregarMateriaisAtivos(MaterialSolicitado[] solicitados,
        CancellationToken ct)
    {
        if (solicitados.Length == 0) return [];
        var materiais = await dados.BuscarMateriais(solicitados.Select(x => x.MaterialId).ToArray(), ct);
        var ativos = materiais.Where(x => x.Ativo).ToDictionary(x => x.Id);
        if (solicitados.Any(x => !ativos.ContainsKey(x.MaterialId)))
            throw new NaoEncontrado("Material ativo não encontrado.");
        return ativos;
    }

    private static Guid[] ValidarServicos(Guid[]? ids)
    {
        if (ids is null || ids.Length is < 1 or > LimiteItens || ids.Distinct().Count() != ids.Length)
            throw new EntradaInvalida($"Informe de 1 a {LimiteItens} serviços distintos.");
        return ids;
    }

    private static MaterialSolicitado[] ValidarMateriais(MaterialSolicitado[]? itens)
    {
        itens ??= [];
        if (itens.Length > LimiteItens || itens.Any(x => x is null || x.Quantidade is < 1 or > 10_000) ||
            itens.Select(x => x.MaterialId).Distinct().Count() != itens.Length)
            throw new EntradaInvalida($"Informe até {LimiteItens} materiais distintos com quantidades entre 1 e 10000.");
        return itens;
    }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
