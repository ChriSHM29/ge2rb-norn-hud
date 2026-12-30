# Review de NORN HUD

Documento de referencia: estado del overlay, notas y qué falta. En cada review se actualizan las tablas y se añade una fila al historial.

- **Fecha:** 2026-12-29
- **Versión:** v2.9.0 (`bb39d9d`) más los cambios de ese día, aún sin publicar: puesto de cada God Arc y regla corregida
- **Partida usada:** guardado real, 679 God Arcs abandonados, cuerpo a cuerpo con Variant Scythe y Sniper
- **Configuración:** Ghost, 720 px de ancho, fondo 0 %, escala 0,95

Las cifras de «Medidas» se midieron ese día. Los porcentajes de avance y las notas son estimaciones de Claude, que también escribió buena parte del programa: conviene leerlas con cautela.

## Historial

| Fecha | Versión | Usuario | Experto | Avance |
|---|---|---|---|---|
| 2026-12-29 | antes de v2.8.0 | 7,3 | 7,3 | 81 % |
| 2026-12-29 | v2.9.0 | 7,8 | 8,3 | sin calcular |
| 2026-12-29 | v2.9.0 + cambios locales | **8,0** | **8,2** | **86 %** |

El 86 % incluye un área que el primer 81 % no contaba: localizar cosas en el juego.

## Notas

| Como usuario | Antes | Ahora | Motivo |
|---|---|---|---|
| Útil en combate | 9 | 9 | Sin cambios |
| Útil fuera de combate | 8,5 | 8,5 | Sin cambios |
| Aspecto | 8,5 | 8,5 | Sin cambios |
| Entenderlo sin ayuda | 8,5 | 8 | *Now* y *End game* se contradicen (hallazgo 1) |
| Datos fiables | 7,5 | 7 | Segunda regla del juego que resultó falsa; corregida solo en local |
| Localizar cosas en el juego | 5 | 7 | God Arcs resueltos; faltan materiales, canjes y crafts |
| **Total (promedio)** | **7,8** | **8,0** | |

| Como experto | Antes | Ahora | Motivo |
|---|---|---|---|
| Rendimiento | 9,5 | 9,5 | Ver medidas |
| Legibilidad | 9 | 9 | Sin texto de 11 px o menos fuera de combate |
| Publicación | 8,5 | 8 | La v2.9.0 publicada tiene la regla equivocada, también en sus notas |
| Fiabilidad | 8 | 8 | Sin cambios |
| Arquitectura de datos | 8 | 8 | Sin cambios |
| Organización de la información | 8 | 8 | Sin cambios |
| Pruebas | 7,5 | 7,5 | La interfaz sigue sin pruebas en el proyecto |
| Código de la interfaz | 7,5 | 7,5 | Sin cambios |
| **Total (promedio)** | **8,3** | **8,2** | |

## Avance por área

| Área | Avance |
|---|---|
| Combate | 95 % |
| MISSION | 94 % |
| SKILLS | 94 % |
| Ajustes y ventana | 94 % |
| BUILDS | 93 % |
| PLANNER y metas | 92 % |
| HUNTS | 92 % |
| Publicación | 90 % |
| Localizar cosas en el juego | 40 % |
| **Funciones (promedio)** | **87 %** |
| **Claridad y limpieza** | **82 %** |

Total = 75 % funciones + 25 % claridad = 86 %.

## Medidas

### Pantallas

«Pantallas de alto» es el contenido dividido entre lo que se ve sin desplazar.

| Pantalla | Palabras antes de la limpieza | Palabras ahora | Pantallas de alto | Se puede pulsar |
|---|---|---|---|---|
| MISSION | 133 | 116 | 1 | 20 |
| PLANNER, metas | 207 | 186 | 1 | 27 |
| PLANNER, objetivo abierto | 158 | 110 | 1 | 17 |
| SKILLS | 472 | 81 | 1 | 28 |
| SKILLS, una skill elegida | 628 | 149 | 1,1 | 28 |
| BUILDS, Now | 375 | 132 | 1 | 25 |
| BUILDS, End game | 363 | 118 | 1 | 27 |
| HUNTS | 207 | 204 | 1,3 | 24 |
| **Suma de estas ocho** | **2.543** | **1.096 (−57 %)** | | |
| Resumen al volver de una caza | no existía | 179 | 1 | 26 |
| Combate, escena simulada con muchos enemigos | – | 102 | 1,2 | 0 |

El ancho del panel y el contenido no eran idénticos en las dos mediciones, así que la comparación es orientativa.

### Rendimiento

| Medida | Valor |
|---|---|
| CPU, 20 s con el juego abierto | 1,5 % de un núcleo |
| Memoria privada (ventana + puente) | 162 MB |
| Estado del juego | 3–4 ms |
| Búsqueda en PLANNER | 7–9 ms |
| Calcular un build | 0,15–0,32 s |

### Código, pruebas y datos

| Medida | Valor |
|---|---|
| Interfaz (C# + XAML) | 9.531 líneas |
| Puente y cálculos (Python, sin pruebas) | 5.626 líneas |
| Pruebas en el proyecto | 165 en 10 archivos, más `test_overlay.py`; todas pasan |
| Controles con clics (fuera del proyecto) | 44 de 44 en tres pasadas seguidas |
| Datos | 531 misiones, 84 Aragami, 555 skills, 3.167 crafts, 2.513 piezas |

## Hallazgos

| # | Gravedad | Hallazgo | Estado |
|---|---|---|---|
| 1 | Alta | BUILDS *Now* pide instalar en Blaasmand el único *Burst: Combo Master* Lv9 y *End game* pide guardarlo para Reinforced Scythe. Ninguna pantalla avisaba de que es el mismo ni de que solo hay uno | Corregido en local después de este review: las dos vistas avisan. Las notas no se han recalculado |
| 2 | Alta | v2.8.0 y v2.9.0 solo aceptan God Arcs del mismo tipo de arma. En el juego basta con el mismo grupo | Corregido en local, sin publicar |
| 3 | Media | *Next hunt* propone misiones de rango 15 sin saber si están desbloqueadas; lo más alto visto en esta partida es rango 13. *Not this one* las quita a mano | Pendiente |
| 4 | Media | Canjes, materiales y crafts se nombran sin decir dónde están en el juego | Falta conocer el orden de esas listas |
| 5 | Media | `TelemetryClient.cs` tiene 19 `catch` sin registro: si un clic no llega al puente, no se avisa | Pendiente |
| 6 | Media | Los controles con clics viven en una carpeta temporal, no en el proyecto | Pendiente |
| 7 | Baja | SKILLS dice «21 for what you wear» y el botón «Show all 20»: uno cuenta God Arcs y el otro filas | Pendiente |
| 8 | Baja | En combate, el 63 % de los textos mide 11 px o menos, y con muchos enemigos la lista se corta. Visto solo en una escena simulada | Por comprobar en una caza |

## Reglas del juego

Los errores más graves vinieron de reglas que se dieron por ciertas sin probarlas. Antes de basar una recomendación en una regla nueva, se comprueba en el juego y se apunta aquí.

### Comprobadas

| Regla | Cómo |
|---|---|
| *By Acquisition* ordena del más nuevo al más antiguo | Dos capturas, 16 de 16 |
| Melee Weapon, Gun y Shield mezclan todos los tipos de su grupo | Las mismas capturas |
| Un God Arc de Long Blade se puede usar en una Variant Scythe | Probado por el jugador; en armas de fuego y escudos se supone igual |
| Las recompensas llegan 1 s y 6 s después de salir del campo | Una caza real de Thin Ice |

### Sin comprobar

- Cómo ordena el juego los canjes, los crafts y los materiales.
- Qué misiones, canjes y rangos están desbloqueados.
- Cuánto daño añade un elemento.
- Qué significan «D.» y «N.» en las partes de Quadriga.

## Qué sigue

1. Publicar v2.9.1 con la regla corregida y el aviso de *Now* y *End game*, y contar el error en sus notas (hallazgos 1 y 2).
2. Igualar el recuento de SKILLS (hallazgo 7).
3. Un buscador único en ⌕ para piezas, God Arcs y materiales.
4. El puesto de canjes, crafts y materiales, con capturas del juego (hallazgo 4).
5. Limitar *Next hunt* al rango del jugador (hallazgo 3).
6. Pasar los controles con clics al proyecto y registrar los fallos de envío (hallazgos 5 y 6).
