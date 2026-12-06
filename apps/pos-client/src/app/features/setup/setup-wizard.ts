import { ChangeDetectionStrategy, Component, computed, inject, output, signal } from '@angular/core';
import { AgentApi } from '../../core/agent-api';
import { AuthStore } from '../../core/auth.store';
import { formatMinor, parseRate } from '../../core/money';
import { RIF_TYPES, formatRifBody, isValidRif, rifDigits, rifValue } from '../../core/rif';

type Paso = 'negocio' | 'tasas' | 'administrador';

/**
 * Asistente de primer arranque.
 *
 * Es lo primero que ve quien instala el programa: registra el negocio, sus tasas y crea el
 * administrador. Hasta que esto no termina, el POS no deja entrar, porque no habría con qué
 * cobrar ni quién autorice.
 */
@Component({
  selector: 'app-setup-wizard',
  templateUrl: './setup-wizard.html',
  styleUrl: './setup-wizard.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SetupWizard {
  private readonly api = inject(AgentApi);
  private readonly auth = inject(AuthStore);

  /** Avisa al marco que la instalación terminó y ya puede mostrar el POS. */
  readonly completed = output<void>();

  protected readonly paso = signal<Paso>('negocio');
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly businessName = signal('');
  protected readonly rifType = signal('J');
  protected readonly rifCode = signal('');
  protected readonly address = signal('');
  protected readonly phone = signal('');
  protected readonly pricesIncludeTax = signal(true);

  protected readonly rifTypes = RIF_TYPES;

  /** Lo que se ve dentro del campo del código: `12345678-9`. */
  protected readonly rifBody = computed(() => formatRifBody(this.rifCode()));

  protected readonly usd = signal('');
  protected readonly eur = signal('');

  protected readonly adminName = signal('');
  protected readonly adminPin = signal('');
  protected readonly adminPin2 = signal('');

  protected readonly pasos: Paso[] = ['negocio', 'tasas', 'administrador'];

  protected readonly indice = computed(() => this.pasos.indexOf(this.paso()) + 1);

  /** Vista previa: cuánto costaría un producto de 10 USD con la tasa tecleada. */
  protected readonly previewUsd = computed(() => {
    const rate = parseRate(this.usd());

    return rate ? formatMinor(Math.round(1000 * rate), 'VES') : null;
  });

  protected readonly previewEur = computed(() => {
    const rate = parseRate(this.eur());

    return rate ? formatMinor(Math.round(1000 * rate), 'VES') : null;
  });

  protected onBusinessName(event: Event): void {
    this.businessName.set((event.target as HTMLInputElement).value);
  }

  protected onTaxId(event: Event): void {
    const input = event.target as HTMLInputElement;
    const digits = rifDigits(input.value);

    this.rifCode.set(digits);

    // Se reescribe el campo: si solo se tecleó una letra, el binding no cambia y el carácter
    // se quedaría en pantalla.
    input.value = formatRifBody(digits);
  }

  protected onRifType(event: Event): void {
    this.rifType.set((event.target as HTMLSelectElement).value);
  }

  protected onAddress(event: Event): void {
    this.address.set((event.target as HTMLTextAreaElement).value);
  }

  protected onPhone(event: Event): void {
    this.phone.set((event.target as HTMLInputElement).value);
  }

  protected onTaxIncluded(event: Event): void {
    this.pricesIncludeTax.set((event.target as HTMLInputElement).checked);
  }

  protected onUsd(event: Event): void {
    this.usd.set((event.target as HTMLInputElement).value);
  }

  protected onEur(event: Event): void {
    this.eur.set((event.target as HTMLInputElement).value);
  }

  protected onAdminName(event: Event): void {
    this.adminName.set((event.target as HTMLInputElement).value);
  }

  protected onAdminPin(event: Event): void {
    this.adminPin.set((event.target as HTMLInputElement).value.replace(/\D/g, '').slice(0, 8));
  }

  protected onAdminPin2(event: Event): void {
    this.adminPin2.set((event.target as HTMLInputElement).value.replace(/\D/g, '').slice(0, 8));
  }

  protected next(): void {
    this.error.set(null);

    if (this.paso() === 'negocio') {
      if (!this.businessName().trim()) {
        this.error.set('Escribe el nombre del negocio.');
        return;
      }

      if (this.rifCode().length > 0 && !isValidRif(this.rifCode())) {
        this.error.set('El RIF lleva 8 dígitos y el verificador: 9 en total.');
        return;
      }

      this.paso.set('tasas');
      return;
    }

    if (this.paso() === 'tasas') {
      if (this.usd().trim() && !parseRate(this.usd())) {
        this.error.set('La tasa del dólar no es un número válido.');
        return;
      }

      if (this.eur().trim() && !parseRate(this.eur())) {
        this.error.set('La tasa del euro no es un número válido.');
        return;
      }

      this.paso.set('administrador');
    }
  }

  protected back(): void {
    this.error.set(null);

    if (this.paso() === 'administrador') {
      this.paso.set('tasas');
    } else if (this.paso() === 'tasas') {
      this.paso.set('negocio');
    }
  }

  protected async finish(): Promise<void> {
    this.error.set(null);

    if (!this.adminName().trim()) {
      this.error.set('Escribe el nombre del administrador.');
      return;
    }

    if (this.adminPin().length < 4) {
      this.error.set('El PIN debe tener al menos 4 dígitos.');
      return;
    }

    if (this.adminPin() !== this.adminPin2()) {
      this.error.set('Los dos PIN no coinciden.');
      return;
    }

    this.busy.set(true);

    try {
      const result = await this.api.completeSetup({
        businessName: this.businessName().trim(),
        taxId: rifValue(this.rifType(), this.rifCode()),
        adminName: this.adminName().trim(),
        adminPin: this.adminPin(),
        bcvUsd: parseRate(this.usd()),
        bcvEur: parseRate(this.eur()),
        pricesIncludeTax: this.pricesIncludeTax(),
        phone: this.phone().trim() || null,
        address: this.address().trim() || null,
      });

      // Entra directo: quien acaba de crear la cuenta es el administrador.
      const loginError = await this.auth.login(result.userId, this.adminPin());

      if (loginError) {
        this.error.set(loginError);
        return;
      }

      // El administrador ya tiene sesión: se piden las tasas del BCV sin bloquear la entrada. Si
      // esta caja no tiene internet todavía, la cita automática las buscará después.
      void this.api.syncRates().catch(() => undefined);

      this.completed.emit();
    } catch (exception) {
      this.error.set(SetupWizard.describe(exception));
    } finally {
      this.busy.set(false);
    }
  }

  private static describe(exception: unknown): string {
    const body = (exception as { error?: { detail?: string; title?: string } })?.error;

    if (body?.title === 'configuracion_completa') {
      return 'Este equipo ya está configurado. Recarga la página.';
    }

    return body?.detail ?? 'No se pudo completar la configuración. Revisa el agente local.';
  }
}
