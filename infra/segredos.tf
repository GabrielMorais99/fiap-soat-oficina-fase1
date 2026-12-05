# Senhas e chaves geradas pelo Terraform. Ficam só no state e no Secret do cluster, nunca no Git.
resource "random_password" "banco" {
  length  = 32
  special = false
}

resource "random_password" "admin" {
  length  = 24
  special = false
}

resource "random_password" "jwt" {
  length  = 64
  special = false
}

resource "random_password" "webhook" {
  length  = 64
  special = false
}

resource "kubernetes_secret_v1" "oficina" {
  metadata {
    name      = "oficina-segredos"
    namespace = kubernetes_namespace_v1.oficina.metadata[0].name
  }

  data = {
    POSTGRES_PASSWORD          = random_password.banco.result
    ConnectionStrings__Oficina = "Host=postgres;Database=oficina;Username=oficina;Password=${random_password.banco.result}"
    Admin__Senha               = random_password.admin.result
    Jwt__Chave                 = random_password.jwt.result
    Webhook__Segredo           = random_password.webhook.result
  }
}
