# EasyOEE — Sistema de Monitorização e Cálculo de OEE

Projeto individual desenvolvido no âmbito da unidade curricular de **Introdução à Engenharia de Software Industrial (IESI)** — Escola Superior Aveiro Norte (ESAN), Universidade de Aveiro.

O **EasyOEE** centraliza o registo de produção e de paragens de equipamentos industriais numa base de dados relacional **PostgreSQL**, calculando automaticamente os indicadores de **Disponibilidade**, **Desempenho**, **Qualidade** e **OEE Global**, bem como a análise de **Pareto de paragens**.

---

## Estrutura do Repositório

```text
IESI-OEE/
├── App                             # Client do OEE para testar Base de dados e Stored Procedures 
├── Base de Dados/                  # Diagrama de Relações Back Up Historico de Querys
├── Diagramas/                      # Diagramas UML (Casos de Uso, Classes) e Modelo ER
├── Documentos Word/                # Especificação de requisitos, casos de uso e relatório
├── Mockup/                         # Protótipos de interface em draw.io (01_Login, 02_Operador, 03_Gestor_OEE)
└── app/                            # Cliente de validação funcional em C# (.NET + Npgsql)
