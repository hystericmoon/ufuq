.PHONY: generate test build install logs

generate:
	xcodegen generate

test:
	swift test --package-path UfuqCore
	xcodebuild -scheme Ufuq -destination 'platform=macOS' test

build:
	xcodebuild -scheme Ufuq -configuration Release -destination 'platform=macOS' build

install: build
	@BUILT=$$(xcodebuild -scheme Ufuq -configuration Release -showBuildSettings | awk -F ' = ' '/ BUILT_PRODUCTS_DIR =/{print $$2; exit}'); \
	APP="$$BUILT/Ufuq.app"; \
	test -f "$$APP/Contents/Resources/AppIcon.icns" || (echo "Missing AppIcon.icns" && exit 1); \
	test -d "$$APP/Contents/Resources/MediaRemoteAdapter" || (echo "Missing MediaRemoteAdapter" && exit 1); \
	test -x "$$APP/Contents/MacOS/ufuq-hook" || (echo "Missing ufuq-hook" && exit 1); \
	pkill -x Ufuq || true; \
	rm -rf /Applications/Ufuq.app; \
	ditto "$$APP" /Applications/Ufuq.app; \
	xattr -cr /Applications/Ufuq.app; \
	open /Applications/Ufuq.app

logs:
	/usr/bin/log show --last 30s --predicate 'process == "Ufuq"' --style compact | tail -n 40
