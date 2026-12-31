# Review de NORN HUD

Documento de referencia: estado del overlay, notas y qué falta. En cada review se actualizan las tablas y se añade una fila al historial.

- **Fecha:** 2026-12-29, al cerrar la fase 2 del plan
- **Versión:** v2.12.0: v2.11.0 más la elección de arma y las debilidades con la fórmula y las defensas del juego (`9fa4572`)
- **Partida usada:** copia del guardado real, 679 God Arcs abandonados, cuerpo a cuerpo con Variant Scythe y Sniper
- **Configuración:** Ghost, 720 px de ancho, fondo 0 %, escala 0,95

Las cifras de «Medidas» se midieron ese día; CPU y memoria son de la v2.9.0. Los porcentajes de avance y las notas son estimaciones de Claude, que también escribió buena parte del programa: conviene leerlas con cautela.

## Historial

| Fecha | Versión | Usuario | Experto | Avance |
|---|---|---|---|---|
| 2026-12-29 | antes de v2.8.0 | 7,3 | 7,3 | 81 % |
| 2026-12-29 | v2.9.0 | 7,8 | 8,3 | sin calcular |
| 2026-12-29 | v2.9.0 + God Arcs con su puesto (salió en v2.9.1) | 8,0 | 8,2 | 86 % |
| 2026-12-29 | v2.9.1 + buscador único | 8,3 | 8,3 | 88 % |
| 2026-12-29 | Lo anterior + fase 1 del plan | 8,3 | 8,4 | 89 % |
| 2026-12-29 | Lo anterior + fase 2 del plan (salió en v2.10.0) | **8,4** | **8,6** | **91 %** |

El primer 81 % no contaba localizar cosas en el juego; los demás sí.

## Notas

| Como usuario | Antes | Ahora | Motivo |
|---|---|---|---|
| Útil en combate | 9 | 9 | La lista ya no se corta, pero falta verlo en una caza real |
| Útil fuera de combate | 9 | 9 | Sin cambios |
| Aspecto | 8,5 | 8,5 | Sin cambios |
| Entenderlo sin ayuda | 8,5 | 9 | Una sola lista de qué hacer y una pestaña menos |
| Datos fiables | 7,5 | 7,5 | Sin cambios |
| Localizar cosas en el juego | 7,5 | 7,5 | Falta el puesto de materiales, canjes y crafts |
| **Total (promedio)** | **8,33** | **8,42** | |

| Como experto | Antes | Ahora | Motivo |
|---|---|---|---|
| Rendimiento | 9,5 | 9,5 | Sin cambios |
| Legibilidad | 9 | 9,5 | Ningún texto por debajo de 12 px, tampoco en combate |
| Publicación | 8,5 | 8,5 | Sin cambios |
| Fiabilidad | 8,5 | 8,5 | Sin cambios |
| Arquitectura de datos | 8 | 8 | Sin cambios |
| Organización de la información | 8 | 9 | Next junta cuatro listas y ⌕ sustituye a SKILLS |
| Pruebas | 8,5 | 8,5 | 94 controles con clics |
| Código de la interfaz | 7,5 | 7,5 | Las funciones largas siguen igual |
| **Total (promedio)** | **8,44** | **8,63** | |

## Avance por área

| Área | Antes | Ahora |
|---|---|---|
| Combate | 95 % | 97 % |
| Next y metas | 94 % | 96 % |
| ⌕ y skills | 94 % | 96 % |
| BUILDS | 95 % | 95 % |
| MISSION | 94 % | 94 % |
| Ajustes y ventana | 94 % | 94 % |
| HUNTS | 92 % | 92 % |
| Publicación | 92 % | 92 % |
| Localizar cosas en el juego | 60 % | 60 % |
| **Funciones (promedio)** | **90 %** | **91 %** |
| **Claridad y limpieza** | **85 %** | **91 %** |

Total = 75 % funciones + 25 % claridad = 91 %.

## Medidas

### Pantallas

«Pantallas de alto» es el contenido dividido entre lo que se ve sin desplazar.

| Pantalla | Palabras antes de la limpieza | Palabras ahora | Pantallas de alto | Se puede pulsar |
|---|---|---|---|---|
| MISSION | 133 | 115 | 1 | 19 |
| Next (antes PLANNER, metas) | 207 | 186 | 1 | 25 |
| Next, un craft abierto | 158 | 109 | 1 | 16 |
| ⌕ sin escribir (antes SKILLS) | 472 | 78 | 1 | 24 |
| ⌕, una skill abierta | 628 | 154 | 1 | 24 |
| BUILDS, Now | 375 | 77 | 1 | 21 |
| BUILDS, End game | 363 | 120 | 1 | 26 |
| HUNTS | 207 | 172 | 1,1 | 23 |
| **Suma de estas ocho** | **2.543** | **1.011 (−60 %)** | | |
| ⌕, con «combo» | no existía | 108 | 1 | 16 |

El ancho del panel y el contenido no eran idénticos en la primera medición, así que la comparación con ella es orientativa.

En combate, con 7 enemigos simulados, el panel pasa de 495 a 259 px de alto y ya no se corta.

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
| Controles con clics (`overlay/ui_tests`) | 94 en 23 s, sin el juego; todos pasan |
| Funciones largas | 7 de Python de más de 80 líneas y 10 de C# de más de 90 |
| Datos | 531 misiones, 84 Aragami, 555 skills, 3.167 crafts, 2.513 piezas |

## Hallazgos

| # | Gravedad | Hallazgo | Estado |
|---|---|---|---|
| 1 | Alta | Las tres cacerías de *Next hunt* son de rango 15 y la más alta jugada es 13. De las 45 misiones útiles para las metas, 25 son de rango 13 o menos. El resumen de caza repite la primera sin decir el rango | Corregido en la fase 1 |
| 2 | Media | «Qué hago ahora» está en cuatro listas: *Do this now* (BUILDS), *Craft now* y *Next hunt* (PLANNER) y *Do this next* (resumen de caza) | Corregido en la fase 2: una sola lista en la pestaña Next, que sustituye a PLANNER |
| 3 | Media | Hay tres cajas de búsqueda: ⌕, la de SKILLS y la de PLANNER. SKILLS y ⌕ muestran casi lo mismo | Corregido en la fase 2: SKILLS vive dentro de ⌕. Queda la caja de «Add a goal», que solo busca qué craftear |
| 4 | Media | 28 `catch` de la interfaz no dejan registro: si un clic no llega al puente, no se avisa ni se sabe después | Corregido en la fase 1. Los que quedan callados son casos normales, como cancelar una búsqueda |
| 5 | Media | Los controles con clics viven en una carpeta temporal, no en el proyecto | Corregido en la fase 1 |
| 6 | Media | Canjes, materiales y crafts no dicen su puesto en el juego, y el de las piezas está por confirmar | Falta ver esas listas |
| 7 | Media | En combate, el 63 % de los textos mide 11 px o menos, y con muchos enemigos la lista se corta. Visto solo en una escena simulada | Corregido en la fase 2; falta verlo en una caza real |
| 8 | Baja | SKILLS dice «21 for what you wear» y el botón «Show all 20»: uno cuenta God Arcs y el otro filas | Corregido en la fase 1 |
| 9 | Baja | ⌕ acepta trozos de palabra: «mars» encuentra *Antiwear Marsh Top* | Corregido en la fase 1: esos resultados esperan detrás de un botón |
| 10 | Baja | `OverlayHudView` y `BossHpBarView` (2.465 líneas) parecen restos de la edición WebView2 en esta rama | Confirmado: solo se abren con `?mode=overlay` y `?mode=hpbar`, que esta edición no usa. Falta decidir si se retiran |
| 11 | Alta | El panel de combate compartía sitio con el del lobby y tapaba el reloj del juego. Visto por el jugador en una caza real, después de este review | Corregido en v2.10.0: cada uno tiene su sitio, y el de combate evita el HUD del juego |
| 12 | Alta | El medidor de DPS perdía el 7 % del daño del grupo en seis cazas grabadas con un compañero online, y hasta el 17 % en una: no contaba el veneno ni los golpes online que quitan más de lo que anuncian. El reloj retrocedía tras 15 s sin pegar | Corregido en v2.11.0. Solo o como anfitrión se cuenta la vida que el propio juego dice que quita cada golpe; de invitado, el daño propio que calcula su juego y el total del grupo, sin nada de los demás. Ya no se deduce nada. Comprobado en cinco partidas reales con NPC, 270.856 de vida en total, sin diferencias, y el veneno en la última (5 envenenamientos, 60 tics, todos de quien los puso). Faltan el online y el modo invitado |
| 13 | Alta | El observador del medidor se descargaba del juego 80 ms después de apagarlo o de cerrar NORN: un golpe detenido dentro volvía a código que ya no estaba y el juego se cerraba. Reproducido 3 de 3 congelando un golpe, fuera del juego | Corregido en v2.11.0: ya no se descarga, solo repone las llamadas. 100 de 100 en la misma prueba |
| 14 | Alta | «What to take» comparaba el ataque y usaba el elemento solo para desempatar: podía recomendar un arma que hacía la décima parte que otra. 82 de 183 recomendaciones revisadas tenían una mejor en el mismo almacén. 6 debilidades y 23 resistencias no eran reales | Corregido en v2.12.0 con la fórmula (`damage.py`) y las tablas del juego (`scripts/apply_game_defences.py`). 92 de 92 golpes del jugador predichos exactos en dos partidas. Sin contar: habilidades y el 20 % extra del francotirador en partes muy blandas |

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
| Tus golpes y los de los personajes del juego quitan lo que anuncian, o nada sobre un cadáver. Los de un compañero online pueden quitar más o menos | Seis cazas grabadas a 60 lecturas por segundo, siendo el anfitrión |
| El veneno y las trampas quitan vida sin que el juego avise de ningún golpe | Las mismas cazas |

### Sin comprobar

- Cómo ordena el juego los canjes, los crafts y los materiales.
- Qué misiones, canjes y rangos están desbloqueados.
- Cuánto daño añade un elemento.
- Qué significan «D.» y «N.» en las partes de Quadriga.

## Plan de mejora

### Lo que no se toca

- **El objetivo:** decirte en segundos qué llevar, dónde pegar y qué hacer después, encima del juego.
- La lectura del juego es de solo lectura; solo el medidor de DPS carga algo en él, y se puede apagar. Lo cargado se queda inactivo hasta cerrar el juego: no debe descargarse nunca.
- El juego baja la vida de los enemigos en dos sitios: los golpes (`0x1F49375`, solo donde se aloja la partida, con el jugador) y el veneno (`0x1E7EFB1`, sin autor). Ghidra lo confirma en las 1.102 funciones que usan esa zona; el código cifrado del juego no se puede leer. El golpe que pone el veneno se ve porque sube los fotogramas que le quedan (`enemigo+0x1D0`). Los avisos de golpe no dicen si llegó a un enemigo vivo, y algunos golpes no se avisan.
- La ficha de cada golpe trae el nivel (`+0x52`, dos bits bajos; 298 de 298 igual que el aviso) y el movimiento del cuerpo (`+0x4C`): los golpes de arma blanca lo llevan y los disparos no, que llevan `+0x54`.
- Mientras un enemigo aparece, el juego le devuelve al instante la vida que le quitan.
- Un invitado manda sus golpes solo al anfitrión (`0x1F43958`) y recibe la vida que queda, no quién la quitó.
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

### Fase 2. Renovación (con boceto antes de programar): hecha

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

| | Antes del plan | Tras la fase 1 | Tras la fase 2 | Tras la fase 3 |
|---|---|---|---|---|
| Usuario | 8,3 | 8,3 (se esperaba 8,5) | 8,4 | 8,9 |
| Experto | 8,3 | 8,4 (se esperaba 8,7) | 8,6 | 8,8 |
| Avance | 88 % | 89 % (se esperaba 91 %) | 91 % | 95 % |

La fase 1 subió menos de lo previsto: arregla fallos, pero lo que más pesa en la nota está en las fases 2 y 3. Son estimaciones. Se vuelve a medir al cerrar cada fase.
