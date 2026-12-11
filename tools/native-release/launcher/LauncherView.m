#import <Cocoa/Cocoa.h>
#import <QuartzCore/QuartzCore.h>
#import <dispatch/dispatch.h>

static NSString *const ReleaseHistoryURL = @"https://github.com/afonasev/spacewars/releases";

static NSColor *Color(CGFloat red, CGFloat green, CGFloat blue, CGFloat alpha) {
    return [NSColor colorWithSRGBRed:red green:green blue:blue alpha:alpha];
}

@interface Launcher : NSObject <NSApplicationDelegate, NSWindowDelegate>
@property NSWindow *window;
@property NSTextField *wordmark, *status;
@property NSButton *version, *play, *secondary;
@property NSDictionary *state;
@property NSPopover *details;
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
    button.frame = NSMakeRect(x, 20, width, 40);
    button.font = [NSFont systemFontOfSize:14 weight:NSFontWeightSemibold];
    button.bordered = NO;
    button.wantsLayer = YES;
    button.layer.cornerRadius = 4;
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
    self.window.backgroundColor = Color(.09, .11, .125, 1);
    NSView *content = self.window.contentView;
    NSView *cover = [[NSView alloc] initWithFrame:NSMakeRect(0, 80, 720, 340)];
    cover.wantsLayer = YES;
    cover.layer.masksToBounds = YES;
    NSURL *art = [NSBundle.mainBundle URLForResource:@"LauncherCover" withExtension:@"png"];
    NSImage *image = art ? [[NSImage alloc] initWithContentsOfURL:art] : nil;
    if (image) {
        cover.layer.contents = (__bridge id)[image CGImageForProposedRect:NULL context:nil hints:nil];
        cover.layer.contentsGravity = kCAGravityResizeAspectFill;
    }
    CAGradientLayer *shade = [CAGradientLayer layer];
    shade.frame = cover.bounds;
    shade.startPoint = CGPointMake(.5, 0);
    shade.endPoint = CGPointMake(.5, .4);
    shade.colors = @[(__bridge id)Color(.03,.05,.06,.46).CGColor,
                     (__bridge id)Color(.03,.05,.06,0).CGColor];
    [cover.layer addSublayer:shade];
    [content addSubview:cover];
    self.wordmark = [self label:@"SPACEWARS" frame:NSMakeRect(26, 19, 655, 65)
                           size:52 weight:NSFontWeightHeavy color:Color(.95,.94,.91,1) parent:cover];
    self.wordmark.font = [NSFont fontWithName:@"AvenirNextCondensed-HeavyItalic" size:53] ?: self.wordmark.font;
    self.status = [self label:@"" frame:NSMakeRect(28, 12, 660, 45)
                         size:15 weight:NSFontWeightMedium color:NSColor.whiteColor parent:cover];
    self.status.maximumNumberOfLines = 2;
    self.status.lineBreakMode = NSLineBreakByWordWrapping;
    self.status.drawsBackground = YES;
    self.status.backgroundColor = Color(.09,.11,.125,.96);
    self.progress = [[NSProgressIndicator alloc] initWithFrame:NSMakeRect(0, 0, 720, 5)];
    self.progress.style = NSProgressIndicatorStyleBar;
    self.progress.minValue = 0;
    self.progress.maxValue = 100;
    self.progress.hidden = YES;
    [cover addSubview:self.progress];
    NSBox *divider = [[NSBox alloc] initWithFrame:NSMakeRect(0, 79, 720, 1)];
    divider.boxType = NSBoxSeparator;
    [content addSubview:divider];

    self.version = [self action:@"Версия" selector:@selector(versionClicked:) x:26 width:290];
    self.version.alignment = NSTextAlignmentLeft;
    self.version.font = [NSFont systemFontOfSize:14];
    self.version.toolTip = @"Сведения о версии и история обновлений";
    self.play = [self action:@"Играть" selector:@selector(playClicked:) x:578 width:116];
    self.play.keyEquivalent = @"\r";
    self.play.layer.backgroundColor = Color(.90,.90,.865,1).CGColor;
    self.secondary = [self action:@"" selector:@selector(secondaryClicked:) x:378 width:190];
    self.secondary.layer.borderColor = Color(.35,.39,.42,1).CGColor;
    self.secondary.layer.borderWidth = 1;
    [self render:@{@"message": @"Проверка обновлений…"}];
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
    if ([self.state isEqualToDictionary:state]) return;
    self.state = state;
    NSString *installed = state[@"version"] ?: @"";
    NSString *caption = installed;
    NSString *prefix = @"Текущая версия ";
    if ([installed hasPrefix:prefix]) {
        NSString *number = [[[installed substringFromIndex:prefix.length] componentsSeparatedByString:@" "] firstObject];
        caption = [NSString stringWithFormat:@"Версия %@%@", number, [installed hasSuffix:@" · test"] ? @" · test" : @""];
    }
    [self setTitle:[(caption.length ? caption : @"Версия") stringByAppendingString:@"  ⌄"]
         forButton:self.version color:Color(.76,.79,.80,1)];
    NSString *message = state[@"message"] ?: @"";
    BOOL quiet = [message isEqualToString:@"Последняя версия — проверено"] ||
                 [message hasPrefix:@"Доступна новая версия "] || [message hasPrefix:@"Готова к установке версия "];
    self.status.stringValue = quiet ? @"" : message;
    self.status.hidden = self.status.stringValue.length == 0;
    NSSize statusSize = [self.status.cell cellSizeForBounds:NSMakeRect(0, 0, 664, 60)];
    self.status.frame = NSMakeRect(28, 12, MIN(664, ceil(statusSize.width) + 6), MIN(56, ceil(statusSize.height) + 2));
    [self.wordmark setFrameOrigin:NSMakePoint(26, self.status.hidden ? 19 : NSMaxY(self.status.frame) + 1)];
    self.busy = [state[@"busy"] boolValue];
    NSString *primary = state[@"primary"];
    if (!primary.length || [primary isEqualToString:@"Играть сейчас"]) primary = @"Играть";
    [self setTitle:primary forButton:self.play color:Color(.125,.145,.15,1)];
    self.play.enabled = !self.busy;
    NSString *action = state[@"secondary"] ?: @"";
    NSString *target = state[@"release"] ?: @"";
    NSString *secondary = action;
    if ([action isEqualToString:@"Обновить"] && target.length) {
        secondary = [@"Обновить до " stringByAppendingString:[target hasPrefix:@"v"] ? [target substringFromIndex:1] : target];
    }
    [self setTitle:secondary forButton:self.secondary color:Color(.86,.89,.90,1)];
    self.secondary.hidden = action.length == 0;
    self.secondary.enabled = !self.busy;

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
    if (self.details.shown) [self refreshDetails];
}

- (void)setTitle:(NSString *)title forButton:(NSButton *)button color:(NSColor *)color {
    button.attributedTitle = [[NSAttributedString alloc] initWithString:title attributes:@{
        NSFontAttributeName: button.font, NSForegroundColorAttributeName: color
    }];
    [button setAccessibilityLabel:title];
}

- (void)refreshDetails {
    const CGFloat width = 350, inset = 16;
    NSView *body = [NSView new];
    NSButton *history = [NSButton buttonWithTitle:@"История обновлений ↗" target:self action:@selector(historyClicked:)];
    history.bezelStyle = NSBezelStyleInline;
    history.bordered = NO;
    history.frame = NSMakeRect(inset, 12, 208, 26);
    history.alignment = NSTextAlignmentLeft;
    [body addSubview:history];
    CGFloat y = NSMaxY(history.frame) + 10;
    for (NSString *key in @[@"highlight", @"message", @"version"]) {
        NSString *text = self.state[key];
        if (!text.length) continue;
        NSTextField *label = [NSTextField wrappingLabelWithString:text];
        label.font = [NSFont systemFontOfSize:14];
        label.textColor = NSColor.labelColor;
        NSSize size = [label.cell cellSizeForBounds:NSMakeRect(0, 0, width - 2*inset, CGFLOAT_MAX)];
        label.frame = NSMakeRect(inset, y, width - 2*inset, ceil(size.height));
        [body addSubview:label];
        y = NSMaxY(label.frame) + 7;
    }
    body.frame = NSMakeRect(0, 0, width, y + 9);
    self.details.contentViewController.view = body;
    self.details.contentSize = body.frame.size;
}

- (void)versionClicked:(NSButton *)sender {
    if (self.details.shown) { [self.details close]; return; }
    self.details = [NSPopover new];
    self.details.behavior = NSPopoverBehaviorTransient;
    self.details.contentViewController = [NSViewController new];
    [self refreshDetails];
    [self.details showRelativeToRect:sender.bounds ofView:sender preferredEdge:NSMaxYEdge];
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
