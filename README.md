# Oficina | Tech Challenge FIAP

O projeto organiza o atendimento de uma oficina mecânica. A oficina recebe o veículo, faz o diagnóstico e disponibiliza um orçamento. O cliente acompanha a ordem e decide se autoriza o serviço. A oficina finaliza a execução, dá baixa no material reservado e registra a entrega.

### Fase 2

Com mais demanda e novas unidades, a aplicação precisava aguentar picos de ordens de serviço e ser publicada sem passos manuais. Nesta fase:

- novas APIs: abertura de OS com cliente, veículo, serviços e peças; consulta de status; webhook de aprovação de orçamento; fila priorizada; aviso de status por e-mail;
- banco versionado com migrations;
- manifestos Kubernetes com autoescala horizontal (HPA) em `k8s/`;
- cluster e banco provisionados com Terraform em `infra/`;
- pipeline que testa, publica a imagem e faz o deploy a cada merge na `main`.

Collection das APIs: [docs/api/oficina.postman_collection.json](docs/api/oficina.postman_collection.json). O Swagger em `/swagger` documenta as mesmas rotas.

## Rodar localmente

Pré-requisito: Docker com Compose. Para rodar os testes na máquina, instale também o SDK do .NET 10.

1. Copie `.env.example` para `.env`.
2. Preencha `POSTGRES_PASSWORD`, `OFICINA_ADMIN_SENHA` (mínimo de 12 caracteres), `OFICINA_JWT_CHAVE` e `OFICINA_WEBHOOK_SEGREDO` (mínimo de 32 bytes cada). Use valores diferentes e aleatórios. Prefira valores hexadecimais para evitar caracteres de escape no Compose e na string de conexão.
3. Execute `docker compose up --build -d`.
4. Abra [Swagger](http://localhost:8080/swagger/index.html). Os e-mails de mudança de status chegam no [Mailpit](http://localhost:8025). A saúde pode ser verificada em [/health/live](http://localhost:8080/health/live) (processo no ar) e [/health/ready](http://localhost:8080/health/ready) (processo e banco). O Kubernetes usa as duas como liveness e readiness probes.

O banco sobe com um volume local. O esquema é versionado com migrations do EF Core em `src/Oficina.Infraestrutura/Migrations`. Por padrão a API aplica as migrations pendentes ao iniciar (`Banco__AplicarMigrations=true`). No Kubernetes essa opção fica desligada e um Job roda `dotnet Oficina.Api.dll --migrar` antes do deploy.

Para criar uma migration depois de mudar o modelo:

```powershell
dotnet tool install --global dotnet-ef --version 10.0.8
dotnet ef migrations add NomeDaMudanca --project src/Oficina.Infraestrutura --output-dir Migrations
```

### Autenticar e testar o fluxo

Faça um `POST /api/auth/token` com `usuario` igual a `OFICINA_ADMIN_USUARIO` e `senha` igual à senha do seu `.env`. No Swagger, abra **Authorize** e cole o `accessToken`. O JWT expira em 30 minutos.

| Passo | Rota | Exemplo |
|---|---|---|
| Criar serviço | `POST /api/admin/servicos` | `{"nome":"Troca de óleo","preco":80}` |
| Criar material | `POST /api/admin/materiais` | `{"nome":"Filtro de óleo","tipo":"Peca","preco":40}`. Para óleo, use `Insumo`. |
| Dar entrada de estoque | `POST /api/admin/materiais/{id}/ajustes-estoque` | `{"quantidade":5}` |
| Abrir a ordem | `POST /api/admin/ordens` | `{"cliente":{"documento":"12ABC34501DE35","nome":"Cliente demonstração","email":"cliente@exemplo.com"},"veiculo":{"placa":"ABC1D23","marca":"Fiat","modelo":"Uno","ano":2015},"servicos":["<uuid>"],"materiais":[{"materialId":"<uuid>","quantidade":1}]}`. Cliente e veículo são criados se não existirem. Guarde o ID e o código retornados. |
| Consultar status | `GET /api/admin/ordens/{id}/status` | Retorna o status atual e a data da última mudança. |
| Iniciar diagnóstico | `POST /api/admin/ordens/{id}/diagnostico` | Sem corpo. |
| Disponibilizar orçamento | `POST /api/admin/ordens/{id}/orcamentos` | `{}` usa os serviços e peças informados na abertura. Envie `servicos` e `materiais` para substituí-los. |
| Acompanhar | `GET /api/acompanhar/{id}` | Envie o código no cabeçalho `X-Codigo-Acompanhamento`. |
| Decidir orçamento | `POST /api/acompanhar/{id}/decisao` | Mesmo cabeçalho e `{"revisao":1,"aprovar":true}`. Com `false`, volta para diagnóstico. |
| Decisão por sistema externo | `POST /api/webhooks/orcamentos` | `{"ordemId":"<uuid>","revisao":1,"aprovado":true,"origem":"app"}` com o cabeçalho `X-Assinatura` igual ao HMAC-SHA256 do corpo em hexadecimal, usando `OFICINA_WEBHOOK_SEGREDO`. Reenvios da mesma decisão são aceitos. |
| Finalizar | `POST /api/admin/ordens/{id}/finalizacao` | Efetiva a baixa do material. |
| Entregar | `POST /api/admin/ordens/{id}/entrega` | Sem corpo. |

O código de acompanhamento é devolvido ao abrir a OS. A oficina deve encaminhá-lo ao cliente junto com o caminho da consulta. O orçamento fica disponível nessa consulta quando emitido. O cliente usa seu código no cabeçalho da requisição. A API guarda apenas o hash do código.

`GET /api/admin/ordens` devolve a fila de atendimento: Em Execução, Aguardando Aprovação, Em Diagnóstico e Recebida, nessa ordem, e as mais antigas primeiro dentro de cada status. Finalizadas e entregues saem da fila sem serem apagadas e continuam acessíveis com `?status=Finalizada` ou `?status=Entregue`.

Cada mudança de status envia um e-mail ao cliente quando ele tem e-mail cadastrado. Sem `Smtp__Host`, a API só registra o aviso no log. Uma falha no envio não desfaz a mudança de status.

A administração pode consultar `GET /api/admin/indicadores/tempo-medio-execucao`. O indicador mede os minutos entre aprovação e finalização das OS concluídas, incluindo as já entregues. É a duração da execução do conjunto de serviços da OS. O MVP não registra cronômetro individual por item.

## Kubernetes

Os manifestos ficam em `k8s/` e são aplicados com Kustomize:

| Arquivo | Recurso |
|---|---|
| `namespace.yaml` | Namespace `oficina` |
| `configmap.yaml` | Configuração sem segredos (SMTP, porta, migrations desligadas na API) |
| `secret.example.yaml` | Modelo do Secret `oficina-segredos` (senha do banco, JWT, webhook). O real é criado pelo Terraform |
| `deployment.yaml` | API com 2 réplicas, initContainer de migrations, probes `/health/ready` e `/health/live`, requests e limits |
| `service.yaml` | NodePort 30080 |
| `hpa.yaml` | HorizontalPodAutoscaler de 2 a 8 réplicas, alvo de 60% de CPU e 75% de memória |
| `mailpit.yaml` | Caixa de e-mail falsa para os avisos de status |

O cluster, o metrics-server, o Secret e o PostgreSQL são criados pelo Terraform. Veja [infra/README.md](infra/README.md). Com eles no ar, o deploy da aplicação é:

```powershell
kubectl apply -k k8s/
kubectl -n oficina get pods,hpa
```

A API responde em http://localhost:30080/swagger. Para ver os e-mails: `kubectl -n oficina port-forward svc/mailpit 8025:8025`.

Para gerar carga e ver o HPA escalar:

```powershell
kubectl -n oficina run carga --image=williamyeh/hey --restart=Never -- -z 90s -c 50 http://oficina-api/health/ready
kubectl -n oficina get hpa oficina-api -w
```

## CI/CD

Dois workflows do GitHub Actions:

| Workflow | Quando roda | O que faz |
|---|---|---|
| `validacao.yml` | Pull requests e push na `main` | Testes com PostgreSQL, cobertura mínima de 80% no domínio, auditoria de pacotes NuGet e subida do Compose |
| `deploy.yml` | Push na `main` e execução manual | Build e testes, imagem Docker publicada no GHCR (`ghcr.io/gabrielmorais99/oficina-api`), `terraform apply` do cluster e do banco, aplicação dos manifestos de `k8s/` com a imagem do commit e teste de fumaça (health e login) |

A `main` é protegida: só recebe código por pull request, com o check `testes` passando.

O deploy cria um cluster kind dentro do runner a cada execução, o que demonstra o fluxo completo sem custo de nuvem. Para um ambiente permanente, os mesmos passos apontariam para um cluster gerenciado, com o state do Terraform num backend remoto e o kubeconfig em um secret do repositório.

## Arquitetura

### Componentes da aplicação

```mermaid
flowchart LR
    admin[Atendente / admin] -->|JWT| api
    cliente[Cliente] -->|código de acompanhamento| api
    externo[Sistema externo<br/>app, WhatsApp] -->|webhook assinado HMAC| api
    subgraph api[Oficina.Api]
        rotas[Rotas REST + Swagger]
    end
    rotas --> aplicacao[Oficina.Aplicacao<br/>casos de uso de OS]
    aplicacao --> dominio[Oficina.Dominio<br/>OS, orçamento, estoque, CPF/CNPJ, placa]
    aplicacao -.porta IDadosOrdens.-> infra[Oficina.Infraestrutura]
    aplicacao -.porta INotificadorStatus.-> infra
    infra --> pg[(PostgreSQL)]
    infra --> smtp[SMTP / Mailpit]
```

As setas pontilhadas são portas: a Aplicação define as interfaces e a Infraestrutura implementa. O Domínio não conhece EF Core, HTTP nem SMTP.

### Infraestrutura provisionada

```mermaid
flowchart TB
    tf[Terraform /infra] --> kind[Cluster kind]
    tf --> ms[metrics-server]
    tf --> sec[Secret oficina-segredos]
    tf --> db[StatefulSet postgres + volume]
    subgraph ns[Namespace oficina]
        sec
        db
        dep[Deployment oficina-api<br/>2 a 8 réplicas]
        hpa[HPA CPU 60% / memória 75%] --> dep
        svc[Service NodePort 30080] --> dep
        mail[Mailpit]
        cm[ConfigMap] --> dep
        sec --> dep
        dep --> db
        dep --> mail
    end
    ms --> hpa
    usuario[localhost:30080] --> svc
```

### Fluxo de deploy

```mermaid
flowchart LR
    pr[Pull request] --> val[validacao.yml<br/>testes, cobertura, auditoria]
    val -->|merge na main| build[Build e testes]
    build --> img[Imagem no GHCR<br/>tag do commit]
    img --> tfa[terraform apply<br/>cluster e banco]
    tfa --> k8s[kubectl apply -k k8s/<br/>initContainer aplica migrations]
    k8s --> smoke[Teste de fumaça<br/>health e login]
```

### Camadas e banco

Um processo ASP.NET Core, um banco e quatro projetos. A API expõe as rotas. A camada de Aplicação coordena as ações da OS. O Domínio define as regras de estado, orçamento, documento, placa e estoque. A Infraestrutura mapeia os dados e implementa a persistência com EF Core e Npgsql. Os CRUDs simples usam o contexto na API e mantêm as validações nas entidades.

Escolhi PostgreSQL porque o modelo precisa de chaves estrangeiras, unicidade de documentos e placas e transações de estoque. Um único `SaveChanges` confirma a alteração da OS e dos materiais. A versão de cada registro impede sobrescritas concorrentes. A aprovação que perder a disputa pelo estoque retorna `409`, e suas alterações são revertidas. O orçamento versionado e o histórico ficam em `jsonb` dentro da OS porque são lidos juntos e não precisam de CRUD próprio.

| Pasta | Conteúdo |
|---|---|
| `src/Oficina.Api` | Rotas, JWT, Swagger e respostas HTTP |
| `src/Oficina.Aplicacao` | Abertura, emissão, decisão, execução e consulta da OS |
| `src/Oficina.Dominio` | Agregados, cadastros, objetos de valor e transições |
| `src/Oficina.Infraestrutura` | Modelo PostgreSQL e persistência |
| `tests/Oficina.Tests` | Testes unitários e HTTP com PostgreSQL |
| `k8s` | Manifestos Kubernetes (Kustomize) |
| `infra` | Terraform do cluster, metrics-server, Secret e banco |
| `.github/workflows` | Validação de PRs e pipeline de deploy |
| `docs/api` | Collection Postman das APIs |
| `docs/ddd` | Event Storming, diagramas e glossário |
| `docs/evidencias` | Resultados da cobertura e da auditoria |

## Testes

Com o PostgreSQL do Compose em execução, aponte para o banco de manutenção `postgres` e use a senha local. Os testes criam um banco temporário isolado e o removem no final. O usuário precisa poder criar e excluir esse banco temporário.

```powershell
$env:OFICINA_TESTE_POSTGRES = 'Host=localhost;Port=5433;Database=postgres;Username=oficina;Password=<senha-do-env>'
dotnet test Oficina.slnx -c Release
dotnet test Oficina.slnx -c Release -p:CollectCoverage=true '-p:Include=[Oficina.Dominio]*' -p:Threshold=80 -p:ThresholdType=line -p:ThresholdStat=total -p:CoverletOutputFormat=cobertura -p:CoverletOutput=../../artifacts/coverage/
dotnet list Oficina.slnx package --vulnerable --include-transitive --format json
```

Em Bash, configure a mesma variável com `export OFICINA_TESTE_POSTGRES='…'`. A cobertura mínima é verificada no assembly `Oficina.Dominio`.

- [Collection das APIs](docs/api/oficina.postman_collection.json)
- [Infraestrutura com Terraform](infra/README.md)
- [Documentação DDD](docs/ddd/README.md)
- [Evidências](docs/evidencias/README.md)
- [Roteiro de apresentação](docs/roteiro-video.md)
- Vídeo da entrega: inserir o link público após a gravação.
