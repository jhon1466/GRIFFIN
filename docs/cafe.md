# Cafetería, novedades y pruebas

**Español** · [English](cafe.en.md) · [中文](cafe.zh.md)

En `fix/cafe` se pueden guardar bebidas favoritas, desbloquear recetas especiales, completar seis temas de conversación por invitado y obtener bonificaciones en combates y barridos. Los cambios se aplican al servidor y a la herramienta de pruebas de protocolo. Se puede seguir usando el cliente original.

> **Uso de IA**
>
> Según el autor de la contribución, **GPT 6.3 (Astra)** generó el código, las pruebas automatizadas y la documentación de este cambio en la cafetería mediante OpenAI Codex.

## Qué aporta cada cambio

| Commit | Qué cambia para el jugador |
| --- | --- |
| [`84b7586`](https://github.com/WhiskyGF2/GRIFFIN/commit/84b75869e22c234e1666772977aa599a13256fe8) Cafetería | En el modo de inicio desde cero, la cafetería empieza en el nivel 1 y puede subir hasta el 5. Las partidas anteriores conservan el nivel, las recetas y los temas completados. Las bebidas favoritas y las recetas desbloqueadas se mantienen al volver a entrar. La tienda respeta las fechas de venta de las recetas de invitados. |
| [`bf599a7`](https://github.com/WhiskyGF2/GRIFFIN/commit/bf599a76bc86effe9255fb6edc64e576176d64a8) Misiones y logros | Cada invitado tiene su propio registro de temas. Repetir un tema solo cuenta una vez y conversar no consume la bebida diaria. Se sincronizan las bebidas consumidas, la popularidad, los objetivos del dormitorio y los contadores del perfil. El cobro individual y el colectivo comparten el historial de recompensas. |
| [`68c9a1b`](https://github.com/WhiskyGF2/GRIFFIN/commit/68c9a1bce54706dff0cd4721f18c9cc6e87182c1) Combates y barridos | Se tiene en cuenta la bebida activa al gastar la energía. Tomar una bebida después de iniciar un combate no añade una bonificación a ese combate. Las derrotas, los abandonos y los combates reanudados tras el reinicio diario no dan bonificaciones de bebida. Si una partida antigua no registra cuándo se gastó la energía, se conservan las recompensas básicas del combate pendiente. |
| [`eafe820`](https://github.com/WhiskyGF2/GRIFFIN/commit/eafe82061c2c30e071949e827593a69ef10d7129) Pruebas automatizadas | Se comprueban partidas nuevas y antiguas, reconexiones, cambios de semana, cobros repetidos, recompensas de combate y el reinicio diario. [CafeSmoke.cs](../Griffin.ProtocolSmoke/CafeSmoke.cs) detalla cómo preparar las cuentas para cada prueba. |

## Tres casos que conviene comprobar

- **El menú sigue abierto al cambiar el día.** El reinicio diario se produce a las 05:00 (UTC+8). Si el menú ya se actualizó al abrirlo o al terminar una conversación anterior, la siguiente sincronización no vuelve a enviarlo.
- **Faltan los recursos del siguiente invitado.** El [calendario](../Griffin.GameServer/Services/CafeSchedule.cs) deja esa semana sin invitado. Durante una semana como máximo, quien haya visto al invitado anterior en la misma conexión puede cerrar la escena pendiente sin sumar temas. Al agotarse el calendario, solo se repite la última serie de semanas completas y consecutivas.
- **Cada recompensa tiene su propio umbral de energía.** En las tablas `1238494`, la bebida 67 otorga la recompensa de nivel de la cafetería cada 10 puntos de energía y permite optar a la recompensa de bebida cada 60. El progreso parcial se acumula entre victorias y barridos con la misma bebida.

## Alcance de las pruebas

- **Pruebas finales de protocolo** sobre `eafe820` con las tablas `1238494`. Se cubrieron los 32 escenarios en 34 ejecuciones. Pasaron las 395 comprobaciones específicas de la cafetería y 769 en total al incluir el inicio de sesión, la reconexión y otras comprobaciones comunes. También pasaron 15 186 comprobaciones locales de los servicios.
- **Compatibilidad con partidas anteriores.** Se preparó una partida con los seis temas del invitado 1001 completados y sin el campo de recompensas cobradas. Al volver a entrar se conservó el progreso y solo se pudo cobrar una vez.
- **Cliente de PC 4.0.5136.** En versiones anteriores se probaron los favoritos, las recetas, las mejoras de bebidas, las conversaciones y el cobro de recompensas. La última ronda usó la herramienta de protocolo y el reloj simulado del juego. Quedan por comprobar la interfaz de Android y el cambio de semana en tiempo real. Si el botón de PC conserva el texto del día anterior, se actualiza al seleccionar otra bebida.
- **Otras pruebas.** En una comparación anterior fallaron las mismas 10 comprobaciones generales en la rama principal `0d5b005` y en la versión de la cafetería de entonces. La última ronda de la cafetería no repitió esa batería de pruebas.

## Cómo reproducir el reinicio diario

Inicia un servidor local aislado con las tablas `1238494` y el modo predeterminado para veteranos. Define `GRIFFIN_SMOKE_EMAIL` y `GRIFFIN_SMOKE_PASSWORD` para una cuenta de prueba sin usar. Ejecuta el siguiente comando desde la raíz del repositorio.

```sh
dotnet run --project Griffin.ProtocolSmoke -- --scenario cafe-reset
```

La prueba guarda el progreso de las bebidas y los temas en la cuenta de prueba. El comando `/timewarp` solo cambia la hora del juego para esa conexión. El menú debe actualizarse una sola vez. Cerrar la conversación pendiente no debe sumar temas y el servidor debe rechazarla cuando llegue el siguiente invitado.
