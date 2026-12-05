output "kubeconfig" {
  description = "Arquivo kubeconfig do cluster (o kind também atualiza ~/.kube/config)."
  value       = kind_cluster.oficina.kubeconfig_path
}

output "contexto_kubectl" {
  description = "Contexto do kubectl para este cluster."
  value       = "kind-${var.nome_cluster}"
}

output "url_api" {
  description = "Endereço da API depois do deploy dos manifestos em k8s/."
  value       = "http://localhost:${var.porta_api}/swagger"
}

output "admin_senha" {
  description = "Senha do usuário admin da API. Ver com: terraform output -raw admin_senha"
  value       = random_password.admin.result
  sensitive   = true
}

output "webhook_segredo" {
  description = "Segredo para assinar as notificações do webhook de orçamento."
  value       = random_password.webhook.result
  sensitive   = true
}
