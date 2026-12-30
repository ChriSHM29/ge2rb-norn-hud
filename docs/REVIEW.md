# Review de NORN HUD

Documento de referencia: estado del overlay, notas y qué falta. En cada review se actualizan las tablas y se añade una fila al historial.

- **Fecha:** 2026-12-29, al cerrar la fase 1 del plan
- **Versión:** v2.9.1 publicada, más el buscador único (`90788e8`) y la fase 1, en local
- **Partida usada:** copia del guardado real, 679 God Arcs abandonados, cuerpo a cuerpo con Variant Scythe y Sniper
- **Configuración:** Ghost, 720 px de ancho, fondo 0 %, escala 0,95

Las cifras de «Medidas» se midieron ese día; las de pantallas y rendimiento son de antes de la fase 1. Los porcentajes de avance y las notas son estimaciones de Claude, que también escribió buena parte del programa: conviene leerlas con cautela.

## Historial

| Fecha | Versión | Usuario | Experto | Avance |
|---|---|---|---|---|
| 2026-12-29 | antes de v2.8.0 | 7,3 | 7,3 | 81 % |
| 2026-12-29 | v2.9.0 | 7,8 | 8,3 | sin calcular |
| 2026-12-29 | v2.9.0 + God Arcs con su puesto (salió en v2.9.1) | 8,0 | 8,2 | 86 % |
| 2026-12-29 | v2.9.1 + buscador único | 8,3 | 8,3 | 88 % |
| 2026-12-29 | Lo anterior + fase 1 del plan | **8,3** | **8,4** | **89 %** |

El primer 81 % no contaba localizar cosas en el juego; los demás sí.

## Notas

| Como usuario | Antes | Ahora | Motivo |
|---|---|---|---|
| Útil en combate | 9 | 9 | Sin cambios |
| Útil fuera de combate | 8,5 | 9 | *Next hunt* propone misiones de los rangos que juegas |
| Aspecto | 8,5 | 8,5 | Sin cambios |
| Entenderlo sin ayuda | 8,5 | 8,5 | Sin cambios |
| Datos fiables | 7,5 | 7,5 | Sin cambios |
| Localizar cosas en el juego | 7,5 | 7,5 | Falta el puesto de materiales, canjes y crafts |
| **Total (promedio)** | **8,25** | **8,33** | |

| Como experto | Antes | Ahora | Motivo |
|---|---|---|---|
| Rendimiento | 9,5 | 9,5 | Sin cambios |
| Legibilidad | 9 | 9 | Sin texto de 11 px o menos fuera de combate |
| Publicación | 8,5 | 8,5 | Sin cambios |
| Fiabilidad | 8 | 8,5 | Un clic que no llega se reintenta, se avisa y queda en el registro |
| Arquitectura de datos | 8 | 8 | Sin cambios |
| Organización de la información | 8 | 8 | «Qué hago ahora» está repartido en cuatro listas (hallazgo 2) |
| Pruebas | 7,5 | 8,5 | 65 controles con clics dentro del proyecto, en 18 s |
| Código de la interfaz | 7,5 | 7,5 | 10 métodos de más de 90 líneas |
| **Total (promedio)** | **8,25** | **8,44** | |

## Avance por área

| Área | Antes | Ahora |
|---|---|---|
| Combate | 95 % | 95 % |
| BUILDS | 95 % | 95 % |
| MISSION | 94 % | 94 % |
| SKILLS | 94 % | 94 % |
| Ajustes y ventana | 94 % | 94 % |
| PLANNER y metas | 90 % | 94 % |
| HUNTS | 92 % | 92 % |
| Publicación | 92 % | 92 % |
| Localizar cosas en el juego | 60 % | 60 % |
| **Funciones (promedio)** | **90 %** | **90 %** |
| **Claridad y limpieza** | **84 %** | **85 %** |

Total = 75 % funciones + 25 % claridad = 89 %.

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
| BUILDS, Now | 375 | 144 | 1 | 25 |
| BUILDS, End game | 363 | 121 | 1 | 27 |
| HUNTS | 207 | 203 | 1,3 | 24 |
| **Suma de estas ocho** | **2.543** | **1.110 (−56 %)** | | |
| Buscador ⌕, con «mars» | no existía | 65 | 1 | 13 |
| Resumen al volver de una caza | no existía | 179 | 1 | 26 |
| Ajustes, módulos | sin medir | 130 | 1 | 22 |
| Combate, escena simulada con muchos enemigos | sin medir | 102 | 1,2 | 0 |

El ancho del panel y el contenido no eran idénticos en la primera medición, así que la comparación con ella es orientativa.

### Rendimiento

| Medida | Valor |
|---|---|
| CPU, 20 s con el juego abierto (v2.9.0) | 1,5 % de un núcleo |
| Memoria privada, ventana + puente (v2.9.0) | 162 MB |
| Estado del juego | 3–4 ms |
| Calcular un build | 0,15–0,32 s |
| Buscar en ⌕, solo el cálculo | 7–17 ms lo normal; 146 ms «burst», 382 ms «an» |
| Primer arranque del `.exe` v2.9.1 | 14 s la primera prueba, 7 s la segunda |

### Código, pruebas y datos

| Medida | Valor |
|---|---|
| Interfaz (C#, sin XAML) | 8.859 líneas |
| Puente y cálculos (Python, sin pruebas) | 5.815 líneas |
| Pruebas en el proyecto | 182 en 11 archivos, más `test_overlay.py`; todas pasan |
| Controles con clics (`overlay/ui_tests`) | 65 en 18 s, sin el juego; todos pasan |
| Funciones largas | 7 de Python de más de 80 líneas y 10 de C# de más de 90 |
| Datos | 531 misiones, 84 Aragami, 555 skills, 3.167 crafts, 2.513 piezas |

## Hallazgos

| # | Gravedad | Hallazgo | Estado |
|---|---|---|---|
| 1 | Alta | Las tres cacerías de *Next hunt* son de rango 15 y la más alta jugada es 13. De las 45 misiones útiles para las metas, 25 son de rango 13 o menos. El resumen de caza repite la primera sin decir el rango | Corregido en la fase 1 |
| 2 | Media | «Qué hago ahora» está en cuatro listas: *Do this now* (BUILDS), *Craft now* y *Next hunt* (PLANNER) y *Do this next* (resumen de caza) | Pendiente |
| 3 | Media | Hay tres cajas de búsqueda: ⌕, la de SKILLS y la de PLANNER. SKILLS y ⌕ muestran casi lo mismo | Pendiente |
| 4 | Media | 28 `catch` de la interfaz no dejan registro: si un clic no llega al puente, no se avisa ni se sabe después | Corregido en la fase 1. Los que quedan callados son casos normales, como cancelar una búsqueda |
| 5 | Media | Los controles con clics viven en una carpeta temporal, no en el proyecto | Corregido en la fase 1 |
| 6 | Media | Canjes, materiales y crafts no dicen su puesto en el juego, y el de las piezas está por confirmar | Falta ver esas listas |
| 7 | Media | En combate, el 63 % de los textos mide 11 px o menos, y con muchos enemigos la lista se corta. Visto solo en una escena simulada | Por comprobar en una caza |
| 8 | Baja | SKILLS dice «21 for what you wear» y el botón «Show all 20»: uno cuenta God Arcs y el otro filas | Corregido en la fase 1 |
| 9 | Baja | ⌕ acepta trozos de palabra: «mars» encuentra *Antiwear Marsh Top* | Corregido en la fase 1: esos resultados esperan detrás de un botón |
| 10 | Baja | `OverlayHudView` y `BossHpBarView` (2.465 líneas) parecen restos de la edición WebView2 en esta rama | Por confirmar |

Corregidos en v2.9.1: el choque entre *Now* y *End game*, y la regla del tipo de arma de los God Arcs.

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

## Plan de mejora

### Lo que no se toca

- **El objetivo:** decirte en segundos qué llevar, dónde pegar y qué hacer después, encima del juego.
- La lectura del juego es de solo lectura; solo el medidor de DPS carga algo en él, y se puede apagar.
- Ligero: hasta 2 % de un núcleo y unos 165 MB con el juego abierto.
- La única petición a internet es el aviso de versión nueva.
- Ninguna función desaparece sin que otra pantalla la cubra antes.
- Cada paso sale por separado, con sus pruebas y los controles con clics en verde.

### Fase 1. Confianza (sin el juego): hecha

| Paso | Qué cambia | Tamaño | Riesgo |
|---|---|---|---|
| 1.1 | *Next hunt* propone primero misiones hasta el rango más alto que has jugado, según HUNTS. Las demás salen aparte, con su rango (hallazgo 1) | Pequeño | Bajo |
| 1.2 | Los controles con clics pasan al proyecto (hallazgo 5) | Mediano | Bajo |
| 1.3 | Los errores callados se registran, y un clic que no llega se avisa (hallazgo 4) | Pequeño | Bajo |
| 1.4 | Recuento de SKILLS y palabras a medias en ⌕ (hallazgos 8 y 9) | Pequeño | Bajo |

### Fase 2. Renovación (con boceto antes de programar)

| Paso | Qué cambia | Tamaño | Riesgo |
|---|---|---|---|
| 2.1 | Una sola lista «What next» que junta instalar, craftear y cazar, ordenada por lo que más ayuda (hallazgo 2) | Grande | Medio |
| 2.2 | SKILLS se integra en ⌕ y en las metas: de cinco pestañas a cuatro (hallazgo 3) | Mediano | Medio |
| 2.3 | Texto de combate más grande y la lista de enemigos sin cortes (hallazgo 7) | Mediano | Medio: es lo que más se usa |

### Fase 3. Datos del juego (con el juego abierto)

| Paso | Qué cambia | Hace falta |
|---|---|---|
| 3.1 | Puesto de piezas, materiales, canjes y crafts (hallazgo 6) | Capturas de esas listas |
| 3.2 | Cuánto daño añade un elemento, para elegir arma con más seguridad | Golpes de prueba al mismo enemigo |

### Fase 4. Orden interno (después de 1.2)

| Paso | Qué cambia | Riesgo |
|---|---|---|
| 4.1 | Partir las funciones más largas, empezando por `read_combat_field_state` (260 líneas) y `RenderHpStrip` (233) | Medio |
| 4.2 | Confirmar y retirar los restos de la edición WebView2 (hallazgo 10) | Bajo |

### Qué se espera

| | Antes del plan | Tras la fase 1 | Tras las fases 2 y 3 |
|---|---|---|---|
| Usuario | 8,3 | 8,3 (se esperaba 8,5) | 9 |
| Experto | 8,3 | 8,4 (se esperaba 8,7) | 9 |
| Avance | 88 % | 89 % (se esperaba 91 %) | 96 % |

La fase 1 subió menos de lo previsto: arregla fallos, pero lo que más pesa en la nota está en las fases 2 y 3. Son estimaciones. Se vuelve a medir al cerrar cada fase.
