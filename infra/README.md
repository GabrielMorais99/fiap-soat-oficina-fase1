# Infraestrutura (Terraform)

Provisiona o ambiente Kubernetes local da oficina com [kind](https://kind.sigs.k8s.io/), que roda o Kubernetes dentro do Docker.

## O que é criado

| Recurso | Arquivo | Descrição |
|---|---|---|
| `kind_cluster.oficina` | `cluster.tf` | Cluster de um nó. A porta 30080 do host vai para o NodePort da API |
| `helm_release.metrics_server` | `cluster.tf` | metrics-server, necessário para o HPA medir CPU e memória |
| `kubernetes_namespace_v1.oficina` | `cluster.tf` | Namespace `oficina` |
| `random_password.*` | `segredos.tf` | Senha do banco, senha do admin, chave JWT e segredo do webhook |
| `kubernetes_secret_v1.oficina` | `segredos.tf` | Secret `oficina-segredos` lido pela API e pelo banco |
| `kubernetes_service_v1.postgres` | `banco.tf` | Service headless `postgres:5432` |
| `kubernetes_stateful_set_v1.postgres` | `banco.tf` | PostgreSQL 18 com volume persistente de 2 GiB |

As senhas ficam no state do Terraform e no Secret do cluster. Nenhuma vai para o Git (`*.tfstate` e `*.tfvars` estão no `.gitignore`).

## Pré-requisitos

- Docker Desktop rodando
- Terraform 1.6 ou mais novo
- kind e kubectl

## Aplicar

```powershell
cd infra
terraform init
terraform apply
```

Depois, publique a aplicação no cluster (na raiz do repositório):

```powershell
docker build -t oficina-api:local .
kind load docker-image oficina-api:local --name oficina
kubectl apply -k k8s/
kubectl -n oficina set image deployment/oficina-api api=oficina-api:local migracao=oficina-api:local
kubectl -n oficina rollout status deployment/oficina-api
```

A API fica em http://localhost:30080/swagger. A senha do admin está em:

```powershell
terraform -chdir=infra output -raw admin_senha
```

## Variáveis

| Variável | Padrão | Uso |
|---|---|---|
| `nome_cluster` | `oficina` | Nome do cluster e do contexto `kind-oficina` |
| `versao_kubernetes` | versão padrão do kind | Imagem do nó, ex.: `kindest/node:v1.34.0` |
| `porta_api` | `30080` | Porta do host para a API |
| `namespace` | `oficina` | Namespace da aplicação |
| `tamanho_volume_banco` | `2Gi` | Volume do PostgreSQL |

## Remover

```powershell
terraform -chdir=infra destroy
```

Isso apaga o cluster inteiro, inclusive os dados do banco.
