CREATE TABLE `audit_entries` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`entity_type` text NOT NULL,
	`entity_id` text NOT NULL,
	`action` text NOT NULL,
	`summary` text NOT NULL,
	`changes` text NOT NULL,
	`actor` text NOT NULL,
	`occurred_at` text NOT NULL
);
--> statement-breakpoint
CREATE INDEX `ix_audit_entries_entity` ON `audit_entries` (`entity_type`,`entity_id`);--> statement-breakpoint
CREATE INDEX `ix_audit_entries_occurred_at` ON `audit_entries` (`occurred_at`);--> statement-breakpoint
CREATE TABLE `budget_movements` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`budget_id` integer NOT NULL,
	`kind` text NOT NULL,
	`amount` real NOT NULL,
	`requisition_id` integer,
	`description` text NOT NULL,
	`amount_after` real NOT NULL,
	`reserved_after` real NOT NULL,
	`spent_after` real NOT NULL,
	`occurred_at` text NOT NULL,
	FOREIGN KEY (`budget_id`) REFERENCES `budgets`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE INDEX `ix_budget_movements_budget` ON `budget_movements` (`budget_id`);--> statement-breakpoint
CREATE TABLE `budget_reservations` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`requisition_id` integer NOT NULL,
	`budget_id` integer NOT NULL,
	`category_id` integer NOT NULL,
	`amount` real NOT NULL,
	FOREIGN KEY (`requisition_id`) REFERENCES `requisitions`(`id`) ON UPDATE no action ON DELETE no action,
	FOREIGN KEY (`budget_id`) REFERENCES `budgets`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE INDEX `ix_budget_reservations_requisition` ON `budget_reservations` (`requisition_id`);--> statement-breakpoint
CREATE INDEX `ix_budget_reservations_budget` ON `budget_reservations` (`budget_id`);--> statement-breakpoint
CREATE TABLE `budgets` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`department_id` integer NOT NULL,
	`category_id` integer NOT NULL,
	`financial_year` integer NOT NULL,
	`amount` real NOT NULL,
	`reserved` real NOT NULL,
	`spent` real NOT NULL,
	`warning_threshold_percent` integer NOT NULL,
	`threshold_reached` integer NOT NULL,
	`created_at` text NOT NULL,
	FOREIGN KEY (`department_id`) REFERENCES `departments`(`id`) ON UPDATE no action ON DELETE no action,
	FOREIGN KEY (`category_id`) REFERENCES `categories`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE UNIQUE INDEX `ux_budgets_department_category_year` ON `budgets` (`department_id`,`category_id`,`financial_year`);--> statement-breakpoint
CREATE INDEX `ix_budgets_financial_year` ON `budgets` (`financial_year`);--> statement-breakpoint
CREATE TABLE `categories` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`code` text NOT NULL,
	`name` text NOT NULL,
	`is_active` integer NOT NULL,
	`created_at` text NOT NULL
);
--> statement-breakpoint
CREATE UNIQUE INDEX `ux_categories_code` ON `categories` (`code`);--> statement-breakpoint
CREATE TABLE `departments` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`code` text NOT NULL,
	`name` text NOT NULL,
	`is_active` integer NOT NULL,
	`created_at` text NOT NULL
);
--> statement-breakpoint
CREATE UNIQUE INDEX `ux_departments_code` ON `departments` (`code`);--> statement-breakpoint
CREATE TABLE `requisition_lines` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`requisition_id` integer NOT NULL,
	`line_number` integer NOT NULL,
	`category_id` integer NOT NULL,
	`description` text NOT NULL,
	`quantity` real NOT NULL,
	`unit_price` real NOT NULL,
	`amount` real NOT NULL,
	FOREIGN KEY (`requisition_id`) REFERENCES `requisitions`(`id`) ON UPDATE no action ON DELETE no action,
	FOREIGN KEY (`category_id`) REFERENCES `categories`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE UNIQUE INDEX `ux_requisition_lines_number` ON `requisition_lines` (`requisition_id`,`line_number`);--> statement-breakpoint
CREATE TABLE `requisitions` (
	`id` integer PRIMARY KEY AUTOINCREMENT NOT NULL,
	`version` integer NOT NULL,
	`department_id` integer NOT NULL,
	`financial_year` integer NOT NULL,
	`title` text NOT NULL,
	`justification` text,
	`needed_by` text,
	`status` text NOT NULL,
	`total` real NOT NULL,
	`requested_by` text NOT NULL,
	`created_at` text NOT NULL,
	`submitted_by` text,
	`submitted_at` text,
	`approved_by` text,
	`approved_at` text,
	`approval_comment` text,
	`rejected_by` text,
	`rejected_at` text,
	`rejection_reason` text,
	`cancelled_by` text,
	`cancelled_at` text,
	`cancellation_reason` text,
	`order_number` text,
	`ordered_by` text,
	`ordered_at` text,
	FOREIGN KEY (`department_id`) REFERENCES `departments`(`id`) ON UPDATE no action ON DELETE no action
);
--> statement-breakpoint
CREATE INDEX `ix_requisitions_department_status` ON `requisitions` (`department_id`,`status`);--> statement-breakpoint
CREATE INDEX `ix_requisitions_financial_year` ON `requisitions` (`financial_year`);--> statement-breakpoint
CREATE UNIQUE INDEX `ux_requisitions_order_number` ON `requisitions` (`order_number`);