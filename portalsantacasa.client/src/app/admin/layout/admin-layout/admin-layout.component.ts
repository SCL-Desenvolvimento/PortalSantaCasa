import { Component, OnInit, OnDestroy, ViewChild } from '@angular/core';
import { Router, NavigationEnd, ActivatedRoute } from '@angular/router';
import { filter, takeUntil } from 'rxjs/operators';
import { Subject } from 'rxjs';

import { AuthService } from '../../../core/services/auth.service';
import { SidebarConfigService, SidebarPermissions } from '../../components/admin-sidebar/sidebar-config.service';
import { AdminSidebarComponent } from '../../components/admin-sidebar/admin-sidebar.component';
import { UserPreferencesService } from '../../../core/services/user-preferences.service';
import { NotificationAlertService } from '../../../core/services/notification-alert.service';
import { SIDEBAR_CONFIG, SidebarItem } from '../../components/admin-sidebar/sidebar-config';

interface Notification {
  id: string;
  type: 'success' | 'error' | 'warning' | 'info';
  message: string;
  timestamp: Date;
}

interface BreadcrumbItem {
  label: string;
  routerLink?: string;
  queryParams?: { [key: string]: any };
}

@Component({
  selector: 'app-admin-layout',
  standalone: false,
  templateUrl: './admin-layout.component.html',
  styleUrl: './admin-layout.component.css'
})
export class AdminLayoutComponent implements OnInit, OnDestroy {
  @ViewChild(AdminSidebarComponent) sidebar!: AdminSidebarComponent;

  private destroy$ = new Subject<void>();

  sidebarCollapsed = false;
  userInfo: string = '';
  canConfigureSidebar = false;
  showBreadcrumb = true;
  currentPageTitle = '';
  breadcrumbParents: BreadcrumbItem[] = [];
  notifications: Notification[] = [];

  constructor(
    private authService: AuthService,
    private sidebarConfigService: SidebarConfigService,
    private router: Router,
    private activatedRoute: ActivatedRoute,
    private preferences: UserPreferencesService,
    private notificationAlertService: NotificationAlertService
  ) { }

  ngOnInit(): void {
    this.userInfo = this.authService.getUserInfo('username') ?? '';
    this.initializeSidebar();
    this.checkUserPermissions();
    this.subscribeToRouterEvents();
    this.updatePageTitleFromRoute();
    this.loadSavedPreferences();
    this.notificationAlertService.initialize();
    this.preferences.preferences$.pipe(takeUntil(this.destroy$)).subscribe(preferences => {
      this.sidebarCollapsed = preferences.sidebarCollapsed;
      this.showBreadcrumb = preferences.showBreadcrumb;
    });
  }

  ngOnDestroy(): void {
    this.destroy$.next();
    this.destroy$.complete();
  }

  logout(): void {
    this.authService.logout();
  }

  onSidebarToggle(collapsed: boolean): void {
    this.sidebarCollapsed = collapsed;
  }

  openMobileSidebar(): void {
    this.sidebar?.toggleSidebar();
  }

  onNavigationChange(itemId: string): void {
    this.updatePageTitle(itemId);
  }

  /**
   * Subscreve aos eventos do router para atualizar o título da página
   */
  private subscribeToRouterEvents(): void {
    this.router.events.pipe(
      filter(event => event instanceof NavigationEnd),
      takeUntil(this.destroy$)
    ).subscribe(() => {
      this.updatePageTitleFromRoute();
    });
  }

  /**
   * Atualiza o título da página baseado na rota atual
   */
  private updatePageTitleFromRoute(): void {
    let route = this.activatedRoute;
    while (route.firstChild) {
      route = route.firstChild;
    }

    this.currentPageTitle = route.snapshot.data['title'] || '';
    this.updateBreadcrumbParents();
  }

  private updateBreadcrumbParents(): void {
    const urlTree = this.router.parseUrl(this.router.url);
    const segments = urlTree.root.children['primary']?.segments ?? [];
    const currentPath = `/${segments.map(segment => segment.path).join('/')}`;

    for (const section of SIDEBAR_CONFIG) {
      const itemPath = this.findSidebarPath(section.items, currentPath, urlTree.queryParams);
      if (!itemPath) continue;

      this.breadcrumbParents = itemPath.slice(0, -1).map(item => ({
        label: item.label,
        routerLink: item.routerLink,
        queryParams: item.queryParams
      }));
      return;
    }

    this.breadcrumbParents = [];
  }

  private findSidebarPath(
    items: SidebarItem[],
    currentPath: string,
    queryParams: { [key: string]: any },
    ancestors: SidebarItem[] = []
  ): SidebarItem[] | null {
    for (const item of items) {
      const path = [...ancestors, item];
      if (item.routerLink === currentPath && this.matchesQueryParams(item, queryParams)) {
        return path;
      }

      if (item.children?.length) {
        const childPath = this.findSidebarPath(item.children, currentPath, queryParams, path);
        if (childPath) return childPath;
      }
    }

    return null;
  }

  private matchesQueryParams(item: SidebarItem, actual: { [key: string]: any }): boolean {
    const expected = item.queryParams;
    if (!expected) return true;

    return Object.entries(expected).every(([key, value]) => {
      const actualValue = actual[key] ?? (value === false ? false : undefined);
      return String(actualValue) === String(value);
    });
  }

  /**
   * Atualiza o título da página baseado no item do sidebar
   */
  private updatePageTitle(itemId: string): void {
    const titleMap: { [key: string]: string } = {
      'dashboard': 'Dashboard',
      'news': 'Gerenciar Notícias',
      'qualityMinute': 'Minuto de Qualidade',
      'events': 'Gerenciar Eventos',
      'birthdays': 'Gerenciar Aniversários',
      'banners': 'Gerenciar Banners',
      'sipat': 'Gerenciar Votações SIPAT',
      'menu': 'Gerenciar Cardápio',
      'feedbacks': 'Gerenciar Feedbacks',
      'documents': 'Gerenciar Documentos',
      'users': 'Gerenciar Usuários',
      'home': 'Início',
      'chat': 'Chat',
      'video-lessons': 'Video Aulas'
    };

    this.currentPageTitle = titleMap[itemId] || '';
  }

  /**
   * Carrega preferências salvas do usuário
   */
  private loadSavedPreferences(): void {
    this.sidebarCollapsed = this.preferences.current.sidebarCollapsed;
    this.showBreadcrumb = this.preferences.current.showBreadcrumb;
  }

  /**
   * Inicializa o sidebar com configurações personalizadas
   */
  private initializeSidebar(): void {
    // Resetar a configuração do sidebar para o padrão antes de adicionar itens dinâmicos
    this.sidebarConfigService.resetToDefault();
    // Configurações baseadas no perfil do usuário
    const userRole = this.getUserRole();

    // Adiciona funcionalidades baseadas no papel do usuário
    if (['superadmin', 'admin', 'manager'].includes(userRole)) {
      //this.sidebarConfigService.addReportsArea();
    }

    // Adiciona chat para todos os usuários
    //this.sidebarConfigService.addChatArea();

    // Adiciona videoaulas se o usuário tem acesso
    if (this.hasVideoLessonsAccess()) {
      //this.sidebarConfigService.addVideoLessonsArea();
    }

    // Configurações específicas da empresa
    this.addCompanySpecificModules();
  }

  /**
   * Adiciona módulos específicos da empresa
   */
  private addCompanySpecificModules(): void {
    // Exemplo: adicionar módulos baseados na configuração da empresa
    // Isso pode vir de uma API ou configuração

    // Simula dados de módulos disponíveis
    const availableModules = this.getAvailableModules();

    availableModules.forEach(module => {
      if (module.enabled) {
        this.sidebarConfigService.addItemToSection('admin-area', {
          id: module.id,
          label: module.name,
          icon: module.icon,
          routerLink: module.route,
          type: 'admin'
        });
      }
    });
  }

  /**
   * Obtém módulos disponíveis (simulado - viria de uma API)
   */
  private getAvailableModules() {
    return [
      { id: 'crm', name: 'CRM', icon: 'fas fa-handshake', route: '/admin/crm', enabled: false },
      { id: 'marketing', name: 'Marketing', icon: 'fas fa-bullhorn', route: '/admin/marketing', enabled: false }
    ];
  }

  /**
   * Configura permissões baseadas no perfil do usuário
   */
  private checkUserPermissions(): void {
    const userRole = this.getUserRole();

    let permissions: SidebarPermissions;

    switch (userRole) {
      case 'superadmin':
      case 'admin':
        permissions = {
          canViewPublicArea: true,
          canViewAdminArea: true,
          canManageUsers: true,
          canManageContent: true,
          canViewReports: true
        };
        this.canConfigureSidebar = true;
        break;

      case 'editor':
      case 'manager':
        permissions = {
          canViewPublicArea: true,
          canViewAdminArea: true,
          canManageUsers: false,
          canManageContent: true,
          canViewReports: true
        };
        break;

      case 'viewer':
        permissions = {
          canViewPublicArea: true,
          canViewAdminArea: true,
          canManageUsers: false,
          canManageContent: false,
          canViewReports: false
        };
        break;

      case 'employee':
        permissions = {
          canViewPublicArea: true,
          canViewAdminArea: false,
          canManageUsers: false,
          canManageContent: false,
          canViewReports: false
        };
        break;

      default:
        permissions = {
          canViewPublicArea: true,
          canViewAdminArea: false,
          canManageUsers: false,
          canManageContent: false,
          canViewReports: false
        };
    }

    this.sidebarConfigService.updatePermissions(permissions);
  }

  /**
   * Obtém o papel do usuário
   */
  private getUserRole(): string {
    return this.authService.getUserInfo('role')?.toLowerCase() ?? '';
  }

  /**
   * Verifica se o usuário tem acesso a videoaulas
   */
  private hasVideoLessonsAccess(): boolean {
    return ['superadmin', 'admin', 'editor', 'manager'].includes(this.getUserRole());
  }

  /**
   * Abre a configuração do sidebar
   */
  openSidebarConfig(): void {
    this.router.navigate(['/admin/sidebar-config']);
  }

  /**
   * Toggle do breadcrumb
   */
  toggleBreadcrumb(): void {
    this.showBreadcrumb = !this.showBreadcrumb;
    this.preferences.update({ showBreadcrumb: this.showBreadcrumb });
  }

  /**
   * Sistema de notificações
   */
  addNotification(type: Notification['type'], message: string): void {
    const notification: Notification = {
      id: Date.now().toString(),
      type,
      message,
      timestamp: new Date()
    };

    this.notifications.push(notification);

    // Remove automaticamente após 5 segundos
    setTimeout(() => {
      this.removeNotification(notification.id);
    }, 5000);
  }

  removeNotification(id: string): void {
    this.notifications = this.notifications.filter(n => n.id !== id);
  }

  trackNotification(index: number, notification: Notification): string {
    return notification.id;
  }

  getNotificationIcon(type: Notification['type']): string {
    const icons = {
      success: 'fas fa-check-circle',
      error: 'fas fa-exclamation-circle',
      warning: 'fas fa-exclamation-triangle',
      info: 'fas fa-info-circle'
    };
    return icons[type];
  }

  /**
   * Métodos para atualizar badges do sidebar
   */
  updateSidebarBadges(): void {
    // Exemplo de como atualizar badges dinamicamente
    if (this.sidebar) {
      this.sidebar.updateBadge('news', 5);
      this.sidebar.updateBadge('events', 2);
      this.sidebar.updateBadge('birthdays', 3);
      this.sidebar.updateOnlineUsers(15);
    }
  }

  /**
   * Método para adicionar seções dinamicamente
   */
  addCustomSection(): void {
    // Exemplo de como adicionar uma seção personalizada
    this.sidebarConfigService.addSection({
      id: 'custom-section',
      title: 'Seção Personalizada',
      type: 'admin',
      items: [
        {
          id: 'custom-item',
          label: 'Item Personalizado',
          icon: 'fas fa-star',
          routerLink: '/admin/custom',
          type: 'admin'
        }
      ]
    });

    this.addNotification('success', 'Seção personalizada adicionada com sucesso!');
  }
}
