import { ChangeDetectionStrategy, Component, OnInit, inject, signal } from '@angular/core';
import { AgentApi } from '../../core/agent-api';
import { AuthStore } from '../../core/auth.store';
import { UserRow } from '../../core/models';

const ROLES = [
  { value: 'Owner', label: 'Administrador' },
  { value: 'Supervisor', label: 'Supervisor' },
  { value: 'Cashier', label: 'Cajero' },
];

/**
 * Usuarios que operan esta caja.
 *
 * Se crean aquí, en el equipo donde van a trabajar, porque el PIN se verifica localmente: sin
 * conexión también se puede entrar. El agente impide quedarse sin administrador.
 */
@Component({
  selector: 'app-users-page',
  templateUrl: './users-page.html',
  styleUrl: './users-page.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class UsersPage implements OnInit {
  private readonly api = inject(AgentApi);
  protected readonly auth = inject(AuthStore);

  protected readonly roles = ROLES;

  protected readonly rows = signal<UserRow[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);

  protected readonly formOpen = signal(false);
  protected readonly editingId = signal<string | null>(null);
  protected readonly fName = signal('');
  protected readonly fRole = signal('Cashier');
  protected readonly fPin = signal('');
  protected readonly fPin2 = signal('');
  protected readonly saving = signal(false);
  protected readonly formError = signal<string | null>(null);

  protected readonly confirming = signal<string | null>(null);

  ngOnInit(): void {
    void this.load();
  }

  protected async load(): Promise<void> {
    this.loading.set(true);
    this.error.set(null);

    try {
      this.rows.set(await this.api.users(true));
    } catch {
      this.error.set('No se pudieron cargar los usuarios. Revisa el agente local.');
    } finally {
      this.loading.set(false);
    }
  }

  protected openNew(): void {
    this.editingId.set(null);
    this.fName.set('');
    this.fRole.set('Cashier');
    this.fPin.set('');
    this.fPin2.set('');
    this.formError.set(null);
    this.formOpen.set(true);
  }

  protected openEdit(row: UserRow): void {
    this.editingId.set(row.id);
    this.fName.set(row.name);
    this.fRole.set(row.role);
    this.fPin.set('');
    this.fPin2.set('');
    this.formError.set(null);
    this.formOpen.set(true);
  }

  protected closeForm(): void {
    this.formOpen.set(false);
  }

  protected onName(event: Event): void {
    this.fName.set((event.target as HTMLInputElement).value);
  }

  protected onRole(event: Event): void {
    this.fRole.set((event.target as HTMLSelectElement).value);
  }

  protected onPin(event: Event): void {
    this.fPin.set((event.target as HTMLInputElement).value.replace(/\D/g, '').slice(0, 8));
  }

  protected onPin2(event: Event): void {
    this.fPin2.set((event.target as HTMLInputElement).value.replace(/\D/g, '').slice(0, 8));
  }

  protected async save(): Promise<void> {
    this.formError.set(null);

    if (!this.fName().trim()) {
      this.formError.set('El nombre es obligatorio.');
      return;
    }

    const editing = this.editingId();
    const pin = this.fPin();

    if (!editing || pin.length > 0) {
      if (pin.length < 4) {
        this.formError.set('El PIN debe tener entre 4 y 8 dígitos.');
        return;
      }

      if (pin !== this.fPin2()) {
        this.formError.set('Los dos PIN no coinciden.');
        return;
      }
    }

    this.saving.set(true);

    try {
      if (editing) {
        await this.api.updateUser(editing, this.fName().trim(), this.fRole(), pin || null);
      } else {
        await this.api.createUser(this.fName().trim(), this.fRole(), pin);
      }

      this.formOpen.set(false);
      this.notice.set(editing ? 'Usuario actualizado.' : 'Usuario creado. Ya puede entrar en esta caja.');
      await this.load();
    } catch (exception) {
      this.formError.set(UsersPage.describe(exception));
    } finally {
      this.saving.set(false);
    }
  }

  protected askDeactivate(id: string): void {
    this.confirming.set(id);
  }

  protected cancelDeactivate(): void {
    this.confirming.set(null);
  }

  protected async deactivate(id: string): Promise<void> {
    this.error.set(null);
    this.notice.set(null);

    try {
      await this.api.deactivateUser(id);
      this.confirming.set(null);
      this.notice.set('Usuario desactivado. No podrá entrar, pero sus ventas se conservan.');
      await this.load();
    } catch (exception) {
      this.confirming.set(null);
      this.error.set(UsersPage.describe(exception));
    }
  }

  protected roleLabel(role: string): string {
    return ROLES.find((x) => x.value === role)?.label ?? role;
  }

  protected isMe(row: UserRow): boolean {
    return this.auth.user()?.id === row.id;
  }

  private static describe(exception: unknown): string {
    const body = (exception as { error?: { detail?: string; title?: string } })?.error;

    if (body?.title === 'sin_permiso') {
      return 'Solo el administrador o un supervisor pueden gestionar usuarios.';
    }

    return body?.detail ?? 'No se pudo guardar el usuario.';
  }
}
