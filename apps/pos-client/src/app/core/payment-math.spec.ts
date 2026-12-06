import { describe, expect, it } from 'vitest';
import { AppliedPayment, calculatePayment } from './payment-math';
import { PaymentMethodView } from './models';

const efectivo: PaymentMethodView = {
  id: 'efectivo',
  code: 'cash_ves',
  name: 'Efectivo Bs',
  currency: 'VES',
  kind: 'Cash',
  affectsDrawer: true,
  requiresReference: false,
  offlinePolicy: 'Allowed',
  unavailableOffline: false,
};

const movil: PaymentMethodView = {
  id: 'movil',
  code: 'pago_movil',
  name: 'Pago Móvil',
  currency: 'VES',
  kind: 'Transfer',
  affectsDrawer: false,
  requiresReference: true,
  offlinePolicy: 'OnlineOnly',
  unavailableOffline: false,
};

const movilSinRed: PaymentMethodView = { ...movil, unavailableOffline: true };

const metodos = [efectivo, movil];

const pago = (amountMinor: number, methodId = 'efectivo'): AppliedPayment => ({
  methodId,
  methodName: methodId,
  amountMinor,
});

describe('calculatePayment', () => {
  it('sin importe tecleado cobra el total exacto', () => {
    const r = calculatePayment(12550, [], '', efectivo, metodos);

    expect(r.currentMinor).toBe(12550);
    expect(r.remainingMinor).toBe(12550);
    expect(r.changeMinor).toBe(0);
    expect(r.blocker).toBeNull();
  });

  it('un pago parcial deja el resto pendiente', () => {
    const r = calculatePayment(12550, [pago(5000)], '20', efectivo, metodos);

    expect(r.appliedMinor).toBe(5000);
    expect(r.remainingMinor).toBe(7550);
    expect(r.currentMinor).toBe(2000);
    expect(r.canAdd).toBe(true);
  });

  it('no deja agregar sin escribir importe: eso lo hace Confirmar', () => {
    const r = calculatePayment(12550, [pago(5000)], '', efectivo, metodos);

    expect(r.canAdd).toBe(false);
    expect(r.currentMinor).toBe(7550);
  });

  it('dos pagos cubren el total sin vuelto', () => {
    const r = calculatePayment(12550, [pago(5000), pago(7550)], '', efectivo, metodos);

    expect(r.appliedMinor).toBe(12550);
    expect(r.remainingMinor).toBe(0);
    expect(r.changeMinor).toBe(0);
    expect(r.canAdd).toBe(false);
  });

  it('calcular el vuelto cuando se cobra de más en efectivo', () => {
    const r = calculatePayment(12550, [pago(20000)], '', efectivo, metodos);

    expect(r.changeMinor).toBe(7450);
    expect(r.blocker).toBeNull();
  });

  it('bloquea el vuelto si no hay efectivo entre los pagos', () => {
    const r = calculatePayment(12550, [pago(13000, 'movil')], '', movil, metodos);

    expect(r.changeMinor).toBe(450);
    expect(r.blocker).toBe('El vuelto solo se entrega en efectivo.');
  });

  it('el vuelto se permite si hay efectivo aunque el tramo actual sea otro medio', () => {
    const r = calculatePayment(10000, [pago(12000, 'efectivo')], '', movil, metodos);

    expect(r.changeMinor).toBe(2000);
    expect(r.blocker).toBeNull();
  });

  it('bloquea un medio que necesita conexión', () => {
    const r = calculatePayment(5000, [], '', movilSinRed, metodos);

    expect(r.blocker).toBe('Pago Móvil necesita conexión.');
  });

  it('bloquea si no hay medio seleccionado', () => {
    const r = calculatePayment(5000, [], '', null, metodos);

    expect(r.blocker).toBe('Elige un medio de pago.');
  });

  it('no deja agregar un tramo de cero', () => {
    const r = calculatePayment(5000, [], '0', efectivo, metodos);

    expect(r.currentMinor).toBe(0);
    expect(r.canAdd).toBe(false);
    expect(r.blocker).toBe('Escribe un importe o cobra el total exacto.');
  });

  it('no permite agregar cuando ya está cubierto', () => {
    const r = calculatePayment(5000, [pago(5000)], '10', efectivo, metodos);

    expect(r.remainingMinor).toBe(0);
    expect(r.canAdd).toBe(false);
    expect(r.changeMinor).toBe(1000);
  });

  it('un importe tecleado mayor que el total genera vuelto', () => {
    const r = calculatePayment(12550, [], '200,00', efectivo, metodos);

    expect(r.currentMinor).toBe(20000);
    expect(r.changeMinor).toBe(7450);
  });
});
