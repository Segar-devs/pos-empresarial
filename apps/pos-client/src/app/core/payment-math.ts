import { PaymentMethodView } from './models';
import { parseEntry } from './money';

export interface AppliedPayment {
  methodId: string;
  methodName: string;
  amountMinor: number;
}

export interface PaymentCalculation {
  appliedMinor: number;
  remainingMinor: number;
  /** Importe del tramo en curso: lo tecleado o, si está vacío, lo que falta. */
  currentMinor: number;
  changeMinor: number;
  canAdd: boolean;
  blocker: string | null;
}

/**
 * Calcula el estado del cobro con pagos divididos.
 *
 * Es una función pura a propósito: el componente solo la usa y muestra el resultado, así que
 * las reglas del cobro se pueden probar sin levantar la interfaz.
 *
 * Ojo: estas reglas **no sustituyen** a las del agente, que es quien decide de verdad. Aquí solo
 * se evita que el cajero llegue a un cobro que el backend va a rechazar.
 */
export function calculatePayment(
  totalMinor: number,
  applied: AppliedPayment[],
  entry: string,
  selected: PaymentMethodView | null,
  methods: PaymentMethodView[],
): PaymentCalculation {
  const appliedMinor = applied.reduce((sum, payment) => sum + payment.amountMinor, 0);
  const remainingMinor = Math.max(0, totalMinor - appliedMinor);

  const currentMinor = entry.length === 0 ? remainingMinor : (parseEntry(entry) ?? 0);
  const changeMinor = Math.max(0, appliedMinor + currentMinor - totalMinor);

  const involved = new Set(applied.map((payment) => payment.methodId));

  if (selected) {
    involved.add(selected.id);
  }

  const hasCash = methods.some((method) => method.affectsDrawer && involved.has(method.id));

  const canAdd = selected !== null && entry.length > 0 && currentMinor > 0 && remainingMinor > 0;

  return {
    appliedMinor,
    remainingMinor,
    currentMinor,
    changeMinor,
    canAdd,
    blocker: resolverBloqueo(selected, applied, currentMinor, changeMinor, hasCash),
  };
}

function resolverBloqueo(
  selected: PaymentMethodView | null,
  applied: AppliedPayment[],
  currentMinor: number,
  changeMinor: number,
  hasCash: boolean,
): string | null {
  if (!selected) {
    return 'Elige un medio de pago.';
  }

  if (selected.unavailableOffline) {
    return `${selected.name} necesita conexión.`;
  }

  if (currentMinor <= 0 && applied.length === 0) {
    return 'Escribe un importe o cobra el total exacto.';
  }

  if (changeMinor > 0 && !hasCash) {
    return 'El vuelto solo se entrega en efectivo.';
  }

  return null;
}
