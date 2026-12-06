# Guía de decisiones — en lenguaje llano

Dos conceptos que hay que decidir antes de programar, explicados sin jerga.

---

## 1. Política de sobreventa

### Qué es

Es qué debe hacer el sistema cuando **ya no hay existencia** de un producto, o cuando no puede
saberlo con certeza porque está desconectado.

### Por qué existe el problema

Ejemplo real:

> Son las 10:00. Quedan 3 franelas talla M.
> Se cae la red y las dos cajas quedan sin servidor.
> La caja 1 vende 2 franelas.
> La caja 2 vende 2 franelas.
> Total vendido: 4. Físicamente hay 3.

Alguien tiene que devolver dinero, o el inventario queda mal para siempre.

La causa es simple: **sin red, una caja no puede preguntarle a la otra qué vendió**. No hay
forma de saberlo en el momento. Por eso el servidor **pre-asigna cantidades** a cada caja
mientras hay conexión. Eso es un *cupo*: "caja 1, puedes vender hasta 2 de este producto sin
consultarme".

Los cupos evitan el 95 % de los casos. La política de sobreventa decide qué pasa en el 5 %
restante: cuando el cupo se agotó y el cliente tiene el producto en la mano.

### Las tres opciones

| Opción | Qué hace | Ventaja | Costo |
|---|---|---|---|
| **A. Bloquear** | Si no hay cupo, el producto no se puede cobrar. | El inventario nunca miente. | Se pierde la venta con el cliente enfrente. |
| **B. Permitir con autorización** | El cajero llama al encargado, que mete su PIN. Se cobra y queda registrado como excepción. | No se pierde la venta y queda rastro de quién la autorizó. | Alguien tiene que estar disponible. |
| **C. Permitir siempre** | Se cobra y se corrige después. | Nunca se pierde una venta. | El inventario se vuelve ficción en pocas semanas. |

### Recomendación

**A por defecto, con B como escape. Nunca C.**

Razón: C parece amable y es la que arruina los inventarios. B es lo que hacen los negocios
reales: el encargado decide, y queda su nombre en el registro.

Detalles que acompañan la decisión:

- Solo aplica a **productos con control de existencias**. Un servicio, un corte de cabello o un
  producto a granel sin control nunca se bloquean.
- La venta autorizada se marca como excepción y aparece en el **reporte de conciliación**, que
  hay que resolver antes del cierre contable.
- Si se permite, el stock puede quedar **negativo**. Eso es un dato verdadero, no un error: el
  sistema debe mostrarlo, no esconderlo.

### Lo único que necesito de ti

> ¿El cajero puede cobrar un producto agotado si el encargado lo autoriza, o prefieres que el
> sistema lo impida siempre?

---

## 2. Hardware

### Qué es

El POS no es solo una pantalla. Para cobrar de verdad tiene que hablar con aparatos físicos.
"Cada terminal" significa **una computadora + estos periféricos**.

### Los aparatos, uno por uno

| Aparato | Qué hace | ¿Obligatorio? |
|---|---|---|
| **Impresora térmica de tickets** (58 mm u 80 mm, estándar ESC/POS) | Imprime el ticket de venta. | **Sí.** |
| **Impresora fiscal homologada** (si el país la exige) | Emite la factura legal con numeración autorizada. Puede sustituir a la térmica. | Depende del modo fiscal. |
| **Cajón de dinero** | Caja metálica que guarda el efectivo. No va a la PC: se conecta a la impresora y se abre sola al cobrar en efectivo. | Sí, si se cobra en efectivo. |
| **Lector de código de barras** (USB) | Lee el código y lo "teclea" en el sistema. No necesita driver ni integración. | Muy recomendado. |
| **Báscula** | Pesa productos que se venden por kilo (charcutería, frutas). | Solo si venden por peso. |
| **Punto de venta bancario** (el aparato de tarjetas) | Cobra con tarjeta. | Si aceptan tarjeta. |
| **Pantalla para el cliente** | Muestra el total al comprador. | Opcional. |

### Por qué pregunto

Cada aparato cambia una parte del programa:

- La **impresora** define el formato del ticket y cómo se abre el cajón.
- Una **impresora fiscal** puede ser la que calcule los totales legales, no el sistema. Eso
  cambia una regla central.
- La **báscula** obliga a manejar cantidades decimales (1,350 kg) y a leer un puerto serie.
- El **punto de venta bancario** define si el cobro con tarjeta se marca solo o lo marca el
  cajero.

### No hace falta comprar nada hoy

Solo necesito saber qué se va a usar, para no diseñar un adaptador que después no encaje. Si
todavía no lo sabes, la respuesta "impresora térmica + lector + cajón" es el mínimo razonable
para empezar.

### Una advertencia sobre la impresora fiscal

En Venezuela la facturación con impresora fiscal homologada tiene una consecuencia fuerte: **la
impresora es la que manda sobre los totales y la numeración**. Si ese es el modo elegido, el
sistema no puede "calcular la factura" por su cuenta y mandarla a imprimir; tiene que enviarle
las líneas y aceptar los totales que la impresora devuelva.

Eso también determina el límite real del trabajo sin conexión: **no es el stock, son los folios
fiscales**. Si el rango de numeración autorizado se agota, no se puede emitir factura aunque
haya producto y efectivo.

---

## 4. Precios que se mueven con la tasa

Este no se decidió antes de programar; salió del uso real y ya está implementado.

### Qué se eligió

Cada presentación declara **cómo se fija su precio**:

| Modo | Qué significa | Qué pasa al cambiar la tasa |
|---|---|---|
| **Bs fijo** | El precio está clavado en bolívares | No cambia |
| **USD** | El precio de referencia está en dólares | Se recalcula: 10,00 USD pasan a costar lo que diga la tasa del día |
| **EUR** | Igual, referenciado al euro | Idem con la tasa del euro |

La tasa se carga en **Ajustes**, una para el dólar BCV y otra para el euro BCV. Al guardarla no
se toca ningún producto: el catálogo entero referenciado en esa divisa se recalcula solo.

### Cómo se muestra, y en qué moneda se cobra

El cobro es **siempre en bolívares**: es la moneda de cuenta del negocio y la que cuadra la caja.
Hay dos ajustes independientes:

- **Moneda en el carrito**: precios del catálogo, líneas y total.
- **Moneda en la pantalla del cliente**: el segundo monitor.

Cada uno ofrece solo bolívares, bolívares + dólares o dólares + bolívares. En el modo "ambos", los
productos se muestran **solo en dólares** (un precio por tarjeta), el carrito en bolívares y el
total en bolívares con la referencia en dólares debajo. Así el dólar aparece una vez por
superficie y no se duplica en cada línea.

El **ticket no depende de esto**: siempre lleva el total en bolívares y la referencia en dólares,
porque es el documento que respalda la venta.

**Cobrar en dólares es otra cosa.** Requiere caja multi-moneda: arqueo por divisa, pagos en
efectivo en dólares, reportes separados y conciliación. La opción de pantalla no hace eso, y
conviene no confundirlas.

### Lo que no se hace, a propósito

- **No se revalorizan ventas pasadas.** Cada línea guarda el precio en Bs y la tasa con la que se
  calculó (valor y versión). Un ticket de ayer se reimprime igual aunque hoy la tasa sea otra.
- **No se redondea el total, se redondea el precio unitario.** Si se redondeara el total, la
  góndola y el ticket dirían cosas distintas y el cliente lo notaría.
- **No se acepta una tasa que no venga del BCV.** Se lee el sitio oficial, no intermediarios. Si
  el BCV publica tarde o publica mal, la última tasa sigue vigente y se puede corregir a mano.

### Cómo se actualiza sola

Cada hora el POS entra al sitio del BCV, lee las tasas del dólar y del euro y las guarda como una
versión nueva **solo si el valor cambió**. Si el BCV no responde, no se inventa nada: se registra
el error, la tasa anterior sigue vigente y la caja sigue vendiendo.

En **Ajustes** se ve la última lectura, cada cuánto se consulta y, si falló, el motivo. Hay un
botón **Actualizar ahora** para no esperar la hora. Si el negocio cierra la automatización
(`Agent__Bcv__Enabled=false`), las tasas vuelven a cargarse a mano.

### El límite que hay que vigilar

Si el BCV deja de publicar o la caja se queda sin internet varios días, el catálogo entero queda
con una tasa vieja. Hoy se ve la fecha de la última lectura en Ajustes; **falta el aviso
bloqueante pasadas 24 h**, que es el siguiente paso de esta pieza.

---

## 5. Estado de las decisiones

| # | Decisión | Estado | Resolución |
|---|---|---|---|
| 1 | Modo fiscal | ✅ **Sí, modo fiscal** | Falta el subtipo: impresora homologada · facturación digital · imprenta autorizada. Ver `01-diseno-offline.md` §6.1. |
| 2 | Sobreventa | ✅ **Bloquear + PIN del encargado** | Opción A por defecto, B como escape auditado. Nunca C. |
| 3 | Mostrar precios | ✅ **Solo USD o Bs** | `display_currencies = ['USD','VES']`. Productos referenciados en EUR se muestran convertidos a Bs. |
| 4 | Medios de pago | ✅ **Muchos, configurables** | Catálogo en base de datos, no `enum`. Ver `01-diseno-offline.md` §10. |
| 5 | Precio por producto | ✅ **Fijo en Bs, en USD o en EUR** | Implementado: la tasa actualiza el catálogo, la venta congela la tasa. Ver §4. |
| 6 | Tasa automática | ✅ **Lectura del sitio del BCV cada hora** | Versionada, con botón de actualización y error visible. Se puede desactivar. |
| 7 | Primer arranque | ✅ **Asistente con administrador** | Registra negocio, tasas y el primer usuario. Los demás los crea él. |
| 8 | Tamaño del piloto | ⬜ Pendiente | Recomendado: 2 cajas para probar sincronización |
| 9 | Hardware | ⬜ Pendiente | Recomendado: térmica + lector + cajón |
| 10 | `dev/pos-app` | ⬜ Pendiente | Recomendado: conservar como referencia y suite de paridad |

### Lo que implican las decisiones tomadas

**Modo fiscal + folios.** Si se elige impresora homologada, la impresora es la autoridad de los
totales y de la numeración: el agente envía líneas y acepta el resultado. Si se elige facturación
digital, el agente numera pero necesita contingencia sin red. La fase 2 no puede empezar sin este
subtipo.

**Sobreventa con PIN.** El cajero puede cobrar un producto agotado solo con autorización de un
encargado. La venta se marca como excepción, aparece en el reporte de conciliación y el stock
puede quedar negativo — mostrado, no escondido.

**Precios en USD/Bs con cobro multimétodo.** El precio y el pago son independientes: un producto
de 10 USD se puede pagar en Bs efectivo, USD efectivo, Pago Móvil o Zelle, y cada pago congela su
propia tasa. Los métodos electrónicos no se pueden cobrar sin conexión.
