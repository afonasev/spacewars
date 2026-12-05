#import <Cocoa/Cocoa.h>
#import <QuartzCore/QuartzCore.h>
#import <dispatch/dispatch.h>

static NSString *const ReleaseHistoryURL = @"https://github.com/afonasev/spacewars/releases";

static NSColor *Color(CGFloat red, CGFloat green, CGFloat blue, CGFloat alpha) {
    return [NSColor colorWithSRGBRed:red green:green blue:blue alpha:alpha];
}

@interface Launcher : NSObject <NSApplicationDelegate, NSWindowDelegate>
@property NSWindow *window;
@property NSTextField *version, *message, *heading, *releaseLabel, *highlight;
@property NSButton *play, *secondary;
@property NSProgressIndicator *progress;
@property BOOL busy;
@end

@implementation Launcher
- (NSTextField *)label:(NSString *)text frame:(NSRect)frame size:(CGFloat)size
                weight:(NSFontWeight)weight color:(NSColor *)color parent:(NSView *)parent {
    NSTextField *label = [NSTextField labelWithString:text];
    label.frame = frame;
    label.font = [NSFont systemFontOfSize:size weight:weight];
    label.textColor = color;
    [parent addSubview:label];
    return label;
}

- (NSButton *)action:(NSString *)title selector:(SEL)selector x:(CGFloat)x width:(CGFloat)width {
    NSButton *button = [NSButton buttonWithTitle:title target:self action:selector];
    button.frame = NSMakeRect(x, 30, width, 44);
    button.font = [NSFont systemFontOfSize:14 weight:NSFontWeightSemibold];
    button.bordered = NO;
    button.wantsLayer = YES;
    button.layer.cornerRadius = 6;
    [self.window.contentView addSubview:button];
    return button;
}

- (void)applicationDidFinishLaunching:(NSNotification *)notification {
    NSURL *iconURL = [NSBundle.mainBundle URLForResource:@"Spacewars" withExtension:@"icns"];
    NSImage *icon = iconURL ? [[NSImage alloc] initWithContentsOfURL:iconURL] : nil;
    if (icon) NSApp.applicationIconImage = icon;

    self.window = [[NSWindow alloc] initWithContentRect:NSMakeRect(0, 0, 720, 420)
                                              styleMask:NSWindowStyleMaskTitled | NSWindowStyleMaskClosable | NSWindowStyleMaskMiniaturizable
                                                backing:NSBackingStoreBuffered defer:NO];
    self.window.title = @"Spacewars";
    self.window.delegate = self;
    self.window.releasedWhenClosed = NO;
    self.window.appearance = [NSAppearance appearanceNamed:NSAppearanceNameDarkAqua];
    self.window.backgroundColor = Color(.055, .09, .14, 1);
    NSView *content = self.window.contentView;
    NSColor *ink = Color(.94, .97, 1, 1);
    NSColor *muted = Color(.76, .84, .91, 1);
    NSColor *accent = Color(.49, .89, .93, 1);

    NSView *cover = [[NSView alloc] initWithFrame:NSMakeRect(24, 122, 672, 278)];
    cover.wantsLayer = YES;
    cover.layer.backgroundColor = Color(.032, .061, .10, 1).CGColor;
    cover.layer.cornerRadius = 10;
    cover.layer.masksToBounds = YES;
    NSString *coverPath = [[NSBundle mainBundle] pathForResource:@"LauncherCover" ofType:@"png"];
    NSImage *coverImage = coverPath ? [[NSImage alloc] initWithContentsOfFile:coverPath] : nil;
    if (coverImage) {
        cover.layer.contents = (__bridge id)[coverImage CGImageForProposedRect:NULL context:nil hints:nil];
        cover.layer.contentsGravity = kCAGravityResizeAspectFill;
    }
    CAGradientLayer *shade = [CAGradientLayer layer];
    shade.frame = cover.bounds;
    shade.startPoint = CGPointMake(0, .5);
    shade.endPoint = CGPointMake(1, .5);
    shade.colors = @[(__bridge id)Color(.028, .054, .09, .98).CGColor,
                     (__bridge id)Color(.028, .054, .09, .85).CGColor,
                     (__bridge id)Color(.028, .054, .09, .0).CGColor];
    shade.locations = @[@0, @.46, @.86];
    [cover.layer addSublayer:shade];
    [content addSubview:cover];

    [self label:@"SPACEWARS" frame:NSMakeRect(22, 228, 300, 28) size:23 weight:NSFontWeightBold color:ink parent:cover];
    self.heading = [self label:@"" frame:NSMakeRect(22, 152, 396, 28) size:17 weight:NSFontWeightSemibold color:accent parent:cover];
    self.releaseLabel = [self label:@"" frame:NSMakeRect(20, 93, 395, 62) size:51 weight:NSFontWeightBold color:ink parent:cover];
    self.highlight = [self label:@"" frame:NSMakeRect(22, 46, 342, 46) size:15 weight:NSFontWeightMedium color:ink parent:cover];
    self.highlight.maximumNumberOfLines = 2;
    self.highlight.cell.usesSingleLineMode = NO;
    self.highlight.cell.wraps = YES;
    self.highlight.cell.truncatesLastVisibleLine = YES;
    self.highlight.lineBreakMode = NSLineBreakByWordWrapping;
    self.message = [self label:@"" frame:NSMakeRect(22, 10, 370, 38) size:13 weight:NSFontWeightRegular color:muted parent:cover];
    self.message.maximumNumberOfLines = 2;
    self.message.cell.usesSingleLineMode = NO;
    self.message.cell.wraps = YES;
    self.message.cell.truncatesLastVisibleLine = YES;
    self.message.lineBreakMode = NSLineBreakByWordWrapping;

    self.version = [self label:@"" frame:NSMakeRect(24, 68, 330, 24) size:12 weight:NSFontWeightMedium color:muted parent:content];
    self.progress = [[NSProgressIndicator alloc] initWithFrame:NSMakeRect(24, 104, 672, 7)];
    self.progress.style = NSProgressIndicatorStyleBar;
    self.progress.minValue = 0;
    self.progress.maxValue = 100;
    self.progress.hidden = YES;
    [content addSubview:self.progress];

    NSButton *history = [self action:@"История обновлений ↗" selector:@selector(historyClicked:) x:24 width:220];
    history.alignment = NSTextAlignmentLeft;
    history.attributedTitle = [[NSAttributedString alloc] initWithString:history.title attributes:@{
        NSFontAttributeName: history.font,
        NSForegroundColorAttributeName: accent,
        NSUnderlineStyleAttributeName: @(NSUnderlineStyleSingle)
    }];
    history.toolTip = @"Открыть все выпуски Spacewars на GitHub";

    self.play = [self action:@"Играть сейчас" selector:@selector(playClicked:) x:522 width:174];
    self.play.keyEquivalent = @"\r";
    self.secondary = [self action:@"" selector:@selector(secondaryClicked:) x:538 width:158];
    self.secondary.hidden = YES;
    [self render:@{@"title": @"Проверяем обновления", @"message": @"Проверка обновлений…"}];
    [self.window center];
    [self.window makeKeyAndOrderFront:nil];
    [NSApp activateIgnoringOtherApps:YES];

    dispatch_async(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED, 0), ^{
        char *line = NULL;
        size_t cap = 0;
        ssize_t length;
        while ((length = getline(&line, &cap, stdin)) > 0) {
            if (length > 16384) break;
            NSData *data = [NSData dataWithBytes:line length:length];
            id json = [NSJSONSerialization JSONObjectWithData:data options:0 error:NULL];
            if ([json isKindOfClass:NSDictionary.class]) {
                NSDictionary *state = json;
                dispatch_async(dispatch_get_main_queue(), ^{ [self render:state]; });
            }
        }
        free(line);
        dispatch_async(dispatch_get_main_queue(), ^{ [NSApp terminate:nil]; });
    });
}

- (void)render:(NSDictionary *)state {
    self.heading.stringValue = state[@"title"] ?: @"Игра готова к запуску";
    self.version.stringValue = state[@"version"] ?: @"";
    self.releaseLabel.stringValue = state[@"release"] ?: @"";
    self.highlight.stringValue = state[@"highlight"] ?: @"";
    NSString *message = state[@"message"] ?: @"";
    BOOL hasRelease = self.releaseLabel.stringValue.length > 0;
    BOOL hasHighlight = self.highlight.stringValue.length > 0;
    self.message.stringValue = state[@"detail"] ?: message;
    self.heading.font = [NSFont systemFontOfSize:hasRelease ? 17 : 29 weight:NSFontWeightSemibold];
    self.heading.frame = hasRelease ? NSMakeRect(22, 157, 380, 28) : NSMakeRect(22, 77, 415, 72);
    self.releaseLabel.hidden = !hasRelease;
    self.highlight.hidden = !hasHighlight;
    self.message.frame = hasHighlight ? NSMakeRect(22, 14, 370, 27) :
                         hasRelease ? NSMakeRect(22, 42, 342, 45) : NSMakeRect(22, 29, 380, 48);

    self.busy = [state[@"busy"] boolValue];
    self.play.title = state[@"primary"] ?: @"Играть сейчас";
    self.play.enabled = !self.busy;
    NSString *secondary = state[@"secondary"] ?: @"";
    self.secondary.title = secondary;
    self.secondary.hidden = secondary.length == 0;
    self.secondary.enabled = !self.busy;
    self.play.frame = NSMakeRect(self.secondary.hidden ? 522 : 352, 30, 174, 44);
    BOOL updateAccent = !self.secondary.hidden && ![secondary isEqualToString:@"Отменить"];
    NSColor *accent = Color(.49, .89, .93, 1);
    NSColor *neutral = Color(.14, .21, .29, 1);
    NSColor *ink = Color(.035, .14, .15, 1);
    self.play.layer.backgroundColor = (updateAccent ? neutral : accent).CGColor;
    self.play.contentTintColor = updateAccent ? NSColor.whiteColor : ink;
    self.secondary.layer.backgroundColor = (updateAccent ? accent : neutral).CGColor;
    self.secondary.contentTintColor = updateAccent ? ink : NSColor.whiteColor;

    // A previously installed helper may still send the old presentation payload.
    NSNumber *loadingFlag = state[@"show_progress"];
    BOOL loading = loadingFlag ? loadingFlag.boolValue :
        [message hasPrefix:@"Загрузка"] || [message isEqualToString:@"Установка…"];
    NSInteger progress = [state[@"progress"] integerValue];
    self.progress.hidden = !loading;
    BOOL indeterminate = progress < 0;
    if (self.progress.indeterminate != indeterminate) self.progress.indeterminate = indeterminate;
    if (loading && indeterminate) {
        [self.progress startAnimation:nil];
    } else {
        [self.progress stopAnimation:nil];
        self.progress.doubleValue = progress;
    }
}

- (void)historyClicked:(id)sender { [NSWorkspace.sharedWorkspace openURL:[NSURL URLWithString:ReleaseHistoryURL]]; }
- (void)playClicked:(id)sender { if (!self.busy) { puts("play"); fflush(stdout); } }
- (void)secondaryClicked:(id)sender { if (!self.busy) { puts("secondary"); fflush(stdout); } }
- (BOOL)applicationSupportsSecureRestorableState:(NSApplication *)app { return YES; }
- (BOOL)applicationShouldTerminateAfterLastWindowClosed:(NSApplication *)app { return YES; }
@end

int main() {
    @autoreleasepool {
        [NSApplication sharedApplication];
        [NSApp setActivationPolicy:NSApplicationActivationPolicyRegular];
        Launcher *delegate = [Launcher new];
        NSApp.delegate = delegate;
        [NSApp run];
    }
    return 0;
}
