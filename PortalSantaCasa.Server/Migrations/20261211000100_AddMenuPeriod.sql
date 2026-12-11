CREATE TABLE IF NOT EXISTS `__EFMigrationsHistory` (
    `MigrationId` varchar(150) NOT NULL,
    `ProductVersion` varchar(32) NOT NULL,
    PRIMARY KEY (`MigrationId`)
);

SET @menu_period_ddl = (
    SELECT IF(COUNT(*) = 0,
        'ALTER TABLE `menus` ADD COLUMN `Periodo` varchar(7) NOT NULL DEFAULT ''DiaTodo''',
        'SELECT 1')
    FROM `information_schema`.`columns`
    WHERE `table_schema` = DATABASE() AND `table_name` = 'menus' AND `column_name` = 'Periodo'
);
PREPARE add_menu_period FROM @menu_period_ddl;
EXECUTE add_menu_period;
DEALLOCATE PREPARE add_menu_period;

INSERT INTO `__EFMigrationsHistory` (`MigrationId`, `ProductVersion`)
VALUES ('20261211000100_AddMenuPeriod', '10.0.16')
ON DUPLICATE KEY UPDATE `ProductVersion` = '10.0.16';
