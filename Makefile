.DEFAULT_GOAL := help
.PHONY: help run demo build test migration doctor setup

help:
	@echo "  make              Show all available commands"
	@awk -F ':.*## ' '/^[a-z]+:.*## / {printf "  make %-12s %s\n", $$1, $$2}' Makefile

run: doctor ## Start with personal data
	SeedSampleData=false aspire run

demo: doctor ## Start with sample data
	SeedSampleData=true aspire run

build: ## Build the solution
	dotnet build

test: ## Run tests
	dotnet test

migration: ## Generate an EF migration with NAME=AddGoals
	@case "$$NAME" in ''|[0-9]*|*[!a-zA-Z0-9_]*) echo 'Usage: make migration NAME=AddGoals' >&2; exit 2;; esac
	dotnet tool restore
	dotnet ef migrations add "$$NAME" --project src/Rupiq.Infrastructure --startup-project src/Rupiq.Seeder --output-dir Data/Migrations

doctor: ## Check prerequisites and suggest fixes
	@sh scripts/doctor.sh

setup: ## Offer to install missing prerequisites
	@sh scripts/doctor.sh setup
