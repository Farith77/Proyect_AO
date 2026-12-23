# Proyecto AO — Sistema de Autorregulación y Control Parental Automático

Arquitectura híbrida offline-first (Motor de Políticas 5 niveles + Clasificador Léxico Multinomial Naive Bayes + Billetera de Tiempo con Economía Conductual).

## Estructura del Repositorio
- AO.Core: Librería de dominio pura (Políticas, Naive Bayes, Billetera de Tiempo y Transacciones idempotentes).
- AO.Agent: Agente de escritorio Windows (.NET 10 WinExe) con captura, enforcement, UI STA, SQLite WAL y sincronización HTTP/SignalR.
- AO.Watcher: Servicio guardián Windows Session 0 (WatcherAO) para resiliencia y anti-tampering.
- AO.Server: Backend .NET 10 Minimal API + EF Core + PostgreSQL + SignalR (ControlHub).
- AO.Dashboard: Interfaz web React 19 + Vite + Tailwind CSS v4 + Recharts (perfiles Tutor y Estudiante).
- AO.Test: Pruebas unitarias (CoreTests), pruebas técnicas (TechnicalTests) y scripts de benchmark.
- installer: Script de empaquetado Inno Setup.
