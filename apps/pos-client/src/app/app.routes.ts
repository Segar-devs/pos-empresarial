import { Routes } from '@angular/router';
import { SalePage } from './features/sale/sale-page';
import { managerGuard } from './core/manager.guard';

export const routes: Routes = [
  {
    path: 'pantalla',
    loadComponent: () =>
      import('./features/display/customer-display').then((m) => m.CustomerDisplay),
    title: 'Pantalla del cliente',
  },
  {
    path: '',
    component: SalePage,
    title: 'Cobrar',
  },
  {
    path: 'admin',
    canActivate: [managerGuard],
    loadComponent: () => import('./features/admin/admin-layout').then((m) => m.AdminLayout),
    children: [
      { path: '', redirectTo: 'productos', pathMatch: 'full' },
      {
        path: 'productos',
        loadComponent: () => import('./features/admin/products-page').then((m) => m.ProductsPage),
        title: 'Productos',
      },
      {
        path: 'ventas',
        loadComponent: () => import('./features/admin/sales-page').then((m) => m.SalesPage),
        title: 'Ventas',
      },
      {
        path: 'reportes',
        loadComponent: () => import('./features/admin/reports-page').then((m) => m.ReportsPage),
        title: 'Reportes',
      },
      {
        path: 'ajustes',
        loadComponent: () => import('./features/admin/settings-page').then((m) => m.SettingsPage),
        title: 'Ajustes',
      },
      {
        path: 'usuarios',
        loadComponent: () => import('./features/admin/users-page').then((m) => m.UsersPage),
        title: 'Usuarios',
      },
    ],
  },
  { path: '**', redirectTo: '' },
];
