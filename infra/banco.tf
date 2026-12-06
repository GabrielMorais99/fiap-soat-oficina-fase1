# PostgreSQL em StatefulSet com volume persistente, acessível na rede do cluster como "postgres:5432".
locals {
  rotulos_banco = {
    "app.kubernetes.io/name"    = "postgres"
    "app.kubernetes.io/part-of" = "oficina"
  }
}

resource "kubernetes_service_v1" "postgres" {
  metadata {
    name      = "postgres"
    namespace = kubernetes_namespace_v1.oficina.metadata[0].name
    labels    = local.rotulos_banco
  }

  spec {
    cluster_ip = "None"
    selector   = { "app.kubernetes.io/name" = "postgres" }

    port {
      name = "postgres"
      port = 5432
    }
  }
}

resource "kubernetes_stateful_set_v1" "postgres" {
  metadata {
    name      = "postgres"
    namespace = kubernetes_namespace_v1.oficina.metadata[0].name
    labels    = local.rotulos_banco
  }

  wait_for_rollout = true

  spec {
    service_name = kubernetes_service_v1.postgres.metadata[0].name
    replicas     = 1

    selector {
      match_labels = { "app.kubernetes.io/name" = "postgres" }
    }

    template {
      metadata {
        labels = local.rotulos_banco
      }

      spec {
        container {
          name  = "postgres"
          image = "postgres:18"

          port {
            name           = "postgres"
            container_port = 5432
          }

          env {
            name  = "POSTGRES_DB"
            value = "oficina"
          }
          env {
            name  = "POSTGRES_USER"
            value = "oficina"
          }
          env {
            name = "POSTGRES_PASSWORD"
            value_from {
              secret_key_ref {
                name = kubernetes_secret_v1.oficina.metadata[0].name
                key  = "POSTGRES_PASSWORD"
              }
            }
          }

          readiness_probe {
            exec {
              command = ["pg_isready", "-U", "oficina", "-d", "oficina"]
            }
            period_seconds = 5
          }

          resources {
            requests = { cpu = "100m", memory = "256Mi" }
            limits   = { cpu = "1", memory = "512Mi" }
          }

          volume_mount {
            name       = "dados"
            mount_path = "/var/lib/postgresql"
          }
        }
      }
    }

    volume_claim_template {
      metadata {
        name = "dados"
      }
      spec {
        access_modes = ["ReadWriteOnce"]
        resources {
          requests = { storage = var.tamanho_volume_banco }
        }
      }
    }
  }
}
